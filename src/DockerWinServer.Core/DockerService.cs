using System.Reactive;
using System.Reactive.Linq;
using Docker.DotNet;
using Docker.DotNet.Models;

namespace DockerWinServer.Core;

/// <summary>Thin wrapper over Docker.DotNet. Local engine via named pipe by default; honours DOCKER_HOST.</summary>
public sealed class DockerService : IDisposable
{
    public const string DefaultPipe = "npipe://./pipe/docker_engine";

    private DockerClient? _client;

    public string Endpoint { get; private set; } = ResolveDefaultEndpoint();

    public bool IsConnected => _client is not null;

    public static string ResolveDefaultEndpoint()
    {
        var host = Environment.GetEnvironmentVariable("DOCKER_HOST");
        if (string.IsNullOrWhiteSpace(host)) return DefaultPipe;
        // docker CLI writes npipe:////./pipe/docker_engine; Docker.DotNet wants npipe://./pipe/docker_engine
        return host.Replace("npipe:////./", "npipe://./", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Connects and verifies the engine answers a ping. Throws on failure.</summary>
    public async Task ConnectAsync(string? endpoint = null, CancellationToken ct = default)
    {
        Disconnect();
        Endpoint = string.IsNullOrWhiteSpace(endpoint) ? ResolveDefaultEndpoint() : endpoint;

        var uri = new Uri(Endpoint);

        // Fail fast with a useful message instead of waiting for a pipe-connect timeout.
        if (uri.Scheme == "npipe" && OperatingSystem.IsWindows())
        {
            var pipePath = $@"\\{uri.Host}{uri.AbsolutePath.Replace('/', '\\')}";
            if (!File.Exists(pipePath))
                throw new InvalidOperationException(
                    $"The Docker engine is not running ({pipePath} does not exist). " +
                    "Start the 'docker' service, or install the engine first.");
        }

        var client = new DockerClientBuilder()
            .WithEndpoint(uri)
            .WithTimeout(TimeSpan.FromSeconds(30))
            .Build();
        try
        {
            using var pingTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            pingTimeout.CancelAfter(TimeSpan.FromSeconds(10));
            await client.System.PingAsync(pingTimeout.Token);
            _client = client;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException($"No response from the Docker engine at {Endpoint} within 10 seconds.");
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public void Disconnect()
    {
        _client?.Dispose();
        _client = null;
    }

    private DockerClient Client => _client ?? throw new InvalidOperationException("Not connected to a Docker engine.");

    public async Task<EngineInfo> GetEngineInfoAsync(CancellationToken ct = default)
    {
        var version = await Client.System.GetVersionAsync(ct);
        var info = await Client.System.GetSystemInfoAsync(ct);
        return new EngineInfo(
            version.Version,
            version.APIVersion,
            $"{info.OperatingSystem} ({info.OSType}/{info.Architecture})",
            info.KernelVersion,
            info.Isolation ?? "",
            (int)info.ContainersRunning,
            (int)info.Containers,
            (int)info.Images);
    }

    public async Task<IReadOnlyList<ContainerItem>> ListContainersAsync(CancellationToken ct = default)
    {
        var list = await Client.Containers.ListContainersAsync(new ContainersListParameters { All = true }, ct);
        return list
            .Select(c => new ContainerItem(
                c.ID,
                c.Names?.FirstOrDefault()?.TrimStart('/') ?? c.ID[..Math.Min(12, c.ID.Length)],
                c.Image,
                c.State,
                c.Status,
                string.Join(", ", (c.Ports ?? [])
                    .Where(p => p.PublicPort != 0)
                    .Select(p => $"{p.PublicPort}->{p.PrivatePort}/{p.Type}")),
                c.Created))
            .OrderByDescending(c => c.IsRunning)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<ImageItem>> ListImagesAsync(CancellationToken ct = default)
    {
        var list = await Client.Images.ListImagesAsync(new ImagesListParameters { All = false }, ct);
        var items = new List<ImageItem>();
        foreach (var img in list)
        {
            var tags = img.RepoTags is { Count: > 0 } ? img.RepoTags : ["<none>:<none>"];
            foreach (var repoTag in tags)
            {
                var idx = repoTag.LastIndexOf(':');
                var (repo, tag) = idx > 0 && !repoTag[idx..].Contains('/')
                    ? (repoTag[..idx], repoTag[(idx + 1)..])
                    : (repoTag, "latest");
                items.Add(new ImageItem(img.ID, repo, tag, img.Size, img.Created));
            }
        }
        return items.OrderBy(i => i.Repository, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Tag).ToList();
    }

    public Task StartContainerAsync(string id, CancellationToken ct = default)
        => Client.Containers.StartContainerAsync(id, new ContainerStartParameters(), ct);

    public Task StopContainerAsync(string id, CancellationToken ct = default)
        => Client.Containers.StopContainerAsync(id, new ContainerStopParameters { WaitBeforeKillSeconds = 10 }, ct);

    public Task RestartContainerAsync(string id, CancellationToken ct = default)
        => Client.Containers.RestartContainerAsync(id, new ContainerRestartParameters { WaitBeforeKillSeconds = 10 }, ct);

    public Task RemoveContainerAsync(string id, bool force, CancellationToken ct = default)
        => Client.Containers.RemoveContainerAsync(id, new ContainerRemoveParameters { Force = force }, ct);

    public Task RemoveImageAsync(string id, bool force, CancellationToken ct = default)
        => Client.Images.DeleteImageAsync(id, new ImageDeleteParameters { Force = force }, ct);

    /// <summary>
    /// Raw Docker event stream. Cold: each subscription opens its own connection and cancels it on dispose.
    /// Errors (including the engine stopping and ending the stream) surface as OnError so callers can retry.
    /// </summary>
    public IObservable<Message> Events() => Observable.Create<Message>(async (observer, ct) =>
    {
        try
        {
            await Client.System.MonitorEventsAsync(
                new ContainerEventsParameters(), new InlineProgress<Message>(observer.OnNext), ct);
            if (!ct.IsCancellationRequested)
                observer.OnError(new IOException("The Docker event stream ended."));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Unsubscribed; nothing to report.
        }
        catch (Exception ex)
        {
            observer.OnError(ex);
        }
    });

    /// <summary>
    /// Ticks (debounced) whenever containers, images, volumes or networks change, and keeps
    /// reconnecting every few seconds if the engine goes away. Never completes; dispose to stop.
    /// </summary>
    public IObservable<Unit> Changes(TimeSpan? debounce = null, TimeSpan? reconnectDelay = null)
    {
        var delay = reconnectDelay ?? TimeSpan.FromSeconds(3);
        return Observable.Defer(Events)
            .Where(m => m.Type is "container" or "image" or "volume" or "network")
            .Select(_ => Unit.Default)
            .Throttle(debounce ?? TimeSpan.FromMilliseconds(300))
            .RetryWhen(errors => errors.SelectMany(_ => Observable.Timer(delay)));
    }

    private sealed class InlineProgress<T>(Action<T> onReport) : IProgress<T>
    {
        // Unlike Progress<T>, reports synchronously and in order instead of posting to a SynchronizationContext.
        public void Report(T value) => onReport(value);
    }

    public void Dispose() => Disconnect();
}
