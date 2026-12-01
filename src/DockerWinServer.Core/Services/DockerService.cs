using System.Globalization;
using System.Reactive;
using System.Reactive.Linq;
using Docker.DotNet;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Services;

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
                throw new InvalidOperationException(Strings.Error_EngineNotRunning);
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
            throw new TimeoutException(Strings.Error_EngineTimeout.Fmt(UserText.DescribeEndpoint(Endpoint)));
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

    private DockerClient Client => _client ?? throw new InvalidOperationException(Strings.Error_NotConnected);

    private int? _hostBuild;
    private string _defaultIsolation = "";

    /// <summary>The engine host's Windows build (from the engine itself, so it is right for remote servers too).</summary>
    public int? HostBuild => _hostBuild;

    public async Task<EngineInfo> GetEngineInfoAsync(CancellationToken ct = default)
    {
        var version = await Client.System.GetVersionAsync(ct);
        var info = await Client.System.GetSystemInfoAsync(ct);

        _hostBuild = WindowsBuild.ParseKernelBuild(info.KernelVersion);
        _defaultIsolation = info.Isolation ?? "";

        return new EngineInfo(
            version.Version,
            version.APIVersion,
            $"{info.OperatingSystem} ({info.OSType}/{info.Architecture})",
            info.KernelVersion,
            _defaultIsolation,
            (int)info.ContainersRunning,
            (int)info.Containers,
            (int)info.Images,
            info.Name ?? "",
            _hostBuild,
            info.DockerRootDir ?? "",
            string.Equals(info.Swarm?.LocalNodeState, "active", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Volumes -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Named volumes plus the host folders containers bind-mount, with the containers that use each. Sizes come from
    /// the engine's disk-usage report, which can be slow on big hosts, so a failure there just leaves sizes blank.
    /// </summary>
    public async Task<IReadOnlyList<VolumeItem>> ListVolumesAsync(IReadOnlyList<ContainerItem> containers, CancellationToken ct = default)
    {
        var response = await Client.Volumes.ListAsync(ct);
        var named = (response.Volumes ?? [])
            .Select(v => new NamedVolume(
                v.Name,
                v.Mountpoint ?? "",
                DateTime.TryParse(v.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var created)
                    ? created : null))
            .ToList();

        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        // Verbose is what makes the engine report a size per volume; limiting the type keeps the call lighter.
        var usage = await TryAsync(() => Client.System.GetDataUsageInfoAsync(
            new SytemDataUsageInfoParameters { Verbose = true, Type = ["volume"] }, ct));
        foreach (var v in usage?.VolumeUsage?.Items ?? [])
            if (v.UsageData is { Size: >= 0 } data) sizes[v.Name] = data.Size;

        return VolumeCatalog.Build(named, sizes, containers);
    }

    public Task CreateVolumeAsync(string name, CancellationToken ct = default)
        => Client.Volumes.CreateAsync(new VolumesCreateParameters { Name = name }, ct);

    /// <summary>Not forced: the engine refuses to remove a volume that is in use.</summary>
    public Task RemoveVolumeAsync(string name, CancellationToken ct = default)
        => Client.Volumes.RemoveAsync(name, false, ct);

    public Task PruneVolumesAsync(CancellationToken ct = default)
        => Client.Volumes.PruneAsync(new VolumesPruneParameters(), ct);

    // ---- Networks ----------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<NetworkItem>> ListNetworksAsync(CancellationToken ct = default)
    {
        var list = await Client.Networks.ListNetworksAsync(new NetworksListParameters(), ct);
        return list
            .Select(n =>
            {
                var ipam = n.IPAM?.Config?.FirstOrDefault();
                string? project = null, adapter = null;
                n.Labels?.TryGetValue("com.docker.compose.project", out project);
                n.Options?.TryGetValue("com.docker.network.windowsshim.interface", out adapter);
                return new NetworkItem(
                    n.ID, n.Name, n.Driver ?? "", ipam?.Subnet ?? "", ipam?.Gateway ?? "",
                    n.Containers?.Count ?? 0, NetworkCatalog.Describe(n.Name, project, adapter));
            })
            .OrderBy(n => n.Name is "nat" ? 0 : 1)
            .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Creates a network with the given Windows driver ("nat", "transparent" or "l2bridge").</summary>
    public Task CreateNetworkAsync(string name, string driver, CancellationToken ct = default)
        => Client.Networks.CreateNetworkAsync(new NetworksCreateParameters { Name = name, Driver = driver }, ct);

    /// <summary>
    /// Containers with the Windows details the UI needs: isolation, whether the image build matches the host,
    /// uptime, and the Compose project. Each extra lookup is best effort: a failure leaves that field blank.
    /// </summary>
    public async Task<IReadOnlyList<ContainerItem>> ListContainersAsync(CancellationToken ct = default)
    {
        var list = await Client.Containers.ListContainersAsync(new ContainersListParameters { All = true }, ct);
        var images = new Dictionary<string, Task<ImageInspectResponse?>>();
        var gate = new SemaphoreSlim(6);
        var now = DateTime.UtcNow;

        Task<ImageInspectResponse?> InspectImage(string id)
        {
            lock (images)
            {
                if (!images.TryGetValue(id, out var task))
                    images[id] = task = TryAsync(() => Client.Images.InspectImageAsync(id, ct));
                return task;
            }
        }

        var items = await Task.WhenAll(list.Select(async c =>
        {
            ContainerInspectResponse? inspect;
            await gate.WaitAsync(ct);
            try { inspect = await TryAsync(() => Client.Containers.InspectContainerAsync(c.ID, ct)); }
            finally { gate.Release(); }

            var image = string.IsNullOrEmpty(c.ImageID) ? null : await InspectImage(c.ImageID);
            var isolation = WindowsBuild.NormalizeIsolation(inspect?.HostConfig?.Isolation, _defaultIsolation);
            var compat = WindowsBuild.CompatFor(WindowsBuild.Runs(image?.Os, image?.OsVersion, _hostBuild), isolation);

            DateTime? started = c.State == "running"
                && DateTime.TryParse(inspect?.State?.StartedAt, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var s)
                ? s : null;

            var project = c.Labels is not null && c.Labels.TryGetValue("com.docker.compose.project", out var p) ? p : "";

            return new ContainerItem(
                c.ID,
                c.Names?.FirstOrDefault()?.TrimStart('/') ?? c.ID[..Math.Min(12, c.ID.Length)],
                c.Image,
                c.State,
                c.Status,
                string.Join(", ", (c.Ports ?? [])
                    .Where(port => port.PublicPort != 0)
                    .Select(port => $"{port.PublicPort}→{port.PrivatePort}")),
                c.Created,
                project,
                isolation,
                compat,
                c.ImageID ?? "",
                WindowsBuild.FormatUptime(started, now),
                image?.OsVersion ?? "",
                (c.Mounts ?? []).Select(m => new MountItem(m.Type ?? "", m.Name ?? "", m.Source ?? "", m.Destination ?? "")).ToList());
        }));

        return items
            .OrderBy(c => c.Project.Length == 0) // compose projects first, standalone last
            .ThenBy(c => c.Project, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(c => c.IsRunning)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Images with their Windows build and whether they run on this host. Pass the containers to fill "used by".</summary>
    public async Task<IReadOnlyList<ImageItem>> ListImagesAsync(IReadOnlyList<ContainerItem>? containers = null, CancellationToken ct = default)
    {
        var list = await Client.Images.ListImagesAsync(new ImagesListParameters { All = false }, ct);
        var inspected = await Task.WhenAll(list.Select(async img =>
            (img.ID, Info: await TryAsync(() => Client.Images.InspectImageAsync(img.ID, ct)))));
        var byId = inspected.ToDictionary(x => x.ID, x => x.Info);

        var items = new List<ImageItem>();
        foreach (var img in list)
        {
            byId.TryGetValue(img.ID, out var info);
            var osVersion = info?.OsVersion ?? "";
            var runs = WindowsBuild.Runs(info?.Os, osVersion, _hostBuild);
            var usedBy = string.Join(", ", (containers ?? []).Where(c => c.ImageId == img.ID).Select(c => c.Name));

            var tags = img.RepoTags is { Count: > 0 } ? img.RepoTags : ["<none>:<none>"];
            foreach (var repoTag in tags)
            {
                var idx = repoTag.LastIndexOf(':');
                var (repo, tag) = idx > 0 && !repoTag[idx..].Contains('/')
                    ? (repoTag[..idx], repoTag[(idx + 1)..])
                    : (repoTag, "latest");
                items.Add(new ImageItem(img.ID, repo, tag, img.Size, img.Created, osVersion, runs, usedBy));
            }
        }
        return items.OrderBy(i => i.Repository, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Tag).ToList();
    }

    private static async Task<T?> TryAsync<T>(Func<Task<T>> action) where T : class
    {
        try { return await action(); }
        catch (Exception) { return null; }
    }

    public Task StartContainerAsync(string id, CancellationToken ct = default)
        => Client.Containers.StartContainerAsync(id, new ContainerStartParameters(), ct);

    public Task StopContainerAsync(string id, CancellationToken ct = default)
        => Client.Containers.StopContainerAsync(id, new ContainerStopParameters { WaitBeforeKillSeconds = 10 }, ct);

    public Task RestartContainerAsync(string id, CancellationToken ct = default)
        => Client.Containers.RestartContainerAsync(id, new ContainerRestartParameters { WaitBeforeKillSeconds = 10 }, ct);

    public Task RemoveContainerAsync(string id, bool force, CancellationToken ct = default)
        => Client.Containers.RemoveContainerAsync(id, new ContainerRemoveParameters { Force = force }, ct);

    /// <summary>
    /// Pulls an image from its registry (public images; no sign-in). Per-layer progress goes to <paramref name="progress"/>.
    /// Throws <see cref="InvalidOperationException"/> with the registry's own message when the pull fails part-way,
    /// because the engine reports those as a message in the stream rather than as an HTTP error.
    /// </summary>
    public async Task PullImageAsync(ImageReference image, IProgress<JSONMessage> progress, RegistryLogin? login = null, CancellationToken ct = default)
    {
        string? failure = null;
        var watched = new InlineProgress<JSONMessage>(m =>
        {
            var error = m.Error?.Message;
            if (!string.IsNullOrWhiteSpace(error)) failure ??= error;
            progress.Report(m);
        });

        await Client.Images.CreateImageAsync(
            new ImagesCreateParameters { FromImage = image.Repository, Tag = image.Tag },
            ToAuth(login), watched, ct);

        if (failure is not null) throw new InvalidOperationException(failure);
    }

    public Task RemoveImageAsync(string id, bool force, CancellationToken ct = default)
        => Client.Images.DeleteImageAsync(id, new ImageDeleteParameters { Force = force }, ct);

    // ---- Registries, tag, push, build, prune ------------------------------------------------------------------

    /// <summary>The engine's auth object for a saved sign-in (Docker Hub uses its legacy address).</summary>
    public static AuthConfig ToAuth(RegistryLogin? login) => login is null
        ? new AuthConfig()
        : new AuthConfig
        {
            Username = login.Username,
            Password = login.Secret,
            ServerAddress = login.Server == RegistryNames.DockerHub ? RegistryNames.DockerHubAuthAddress : login.Server,
        };

    /// <summary>Asks the registry to check a sign-in. Throws when it is refused.</summary>
    public async Task CheckLoginAsync(RegistryLogin login, CancellationToken ct = default)
        => await Client.System.AuthenticateAsync(ToAuth(login), ct);

    public Task TagImageAsync(string imageId, ImageReference target, CancellationToken ct = default)
        => Client.Images.TagImageAsync(imageId, new ImageTagParameters { RepositoryName = target.Repository, Tag = target.Tag }, ct);

    /// <summary>Pushes an image to its registry using the saved sign-in for that registry, if any.</summary>
    public async Task PushImageAsync(ImageReference image, RegistryLogin? login, IProgress<JSONMessage> progress, CancellationToken ct = default)
    {
        var failure = new StreamFailure();
        await Client.Images.PushImageAsync(image.Repository, new ImagePushParameters { Tag = image.Tag },
            ToAuth(login), failure.Watch(progress), ct);
        failure.ThrowIfAny();
    }

    /// <summary>True when the image is already on this server (so a run does not need to pull it first).</summary>
    public async Task<bool> ImageExistsAsync(string image, CancellationToken ct = default)
    {
        try
        {
            await Client.Images.InspectImageAsync(image, ct);
            return true;
        }
        catch (DockerApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    /// <summary>Builds an image from a folder that contains a Dockerfile.</summary>
    public async Task BuildImageAsync(string folder, BuildOptions options, IProgress<JSONMessage> progress, CancellationToken ct = default)
    {
        await using var context = BuildContext.CreateTar(folder, out _);
        var failure = new StreamFailure();
        await Client.Images.BuildImageFromDockerfileAsync(
            new ImageBuildParameters
            {
                Tags = [options.Tag.Display],
                Remove = true,
                Dockerfile = "Dockerfile",
                BuildArgs = options.Args.ToDictionary(a => a.Key, a => a.Value),
                Target = options.Target,
                NoCache = options.NoCache,
            },
            context, [], new Dictionary<string, string>(), failure.Watch(progress), ct);
        failure.ThrowIfAny();
    }

    /// <summary>Removes images no container uses. With <paramref name="all"/> false only untagged ("dangling") ones go.</summary>
    public async Task<(int Count, long BytesFreed)> PruneImagesAsync(bool all, CancellationToken ct = default)
    {
        var result = await Client.Images.PruneImagesAsync(new ImagesPruneParameters
        {
            Filters = new Dictionary<string, IDictionary<string, bool>> { ["dangling"] = new Dictionary<string, bool> { [all ? "false" : "true"] = true } },
        }, ct);
        return (result.ImagesDeleted?.Count ?? 0, (long)result.SpaceReclaimed);
    }

    /// <summary>The engine reports a failed pull, push or build as a message inside the stream, not as an HTTP error.</summary>
    private sealed class StreamFailure
    {
        private string? _message;

        public IProgress<JSONMessage> Watch(IProgress<JSONMessage> inner) => new InlineProgress<JSONMessage>(m =>
        {
            var error = m.Error?.Message;
            if (!string.IsNullOrWhiteSpace(error)) _message ??= error;
            inner.Report(m);
        });

        public void ThrowIfAny()
        {
            if (_message is not null) throw new InvalidOperationException(_message);
        }
    }

    // ---- Run a container --------------------------------------------------------------------------------------

    /// <summary>Creates a container from the form's settings and starts it. Returns the new container's id.</summary>
    public async Task<string> RunContainerAsync(RunSpec spec, CancellationToken ct = default)
    {
        var host = new HostConfig
        {
            Binds = spec.Volumes.Select(v => v.Bind).ToList(),
            PortBindings = spec.Ports.GroupBy(p => p.ContainerKey).ToDictionary(
                g => g.Key,
                g => (IList<PortBinding>)g.Select(p => new PortBinding { HostPort = p.HostPort }).ToList()),
            RestartPolicy = new RestartPolicy
            {
                Name = spec.Restart switch
                {
                    RestartMode.Always => RestartPolicyKind.Always,
                    RestartMode.UnlessStopped => RestartPolicyKind.UnlessStopped,
                    RestartMode.OnFailure => RestartPolicyKind.OnFailure,
                    _ => RestartPolicyKind.No,
                },
                MaximumRetryCount = spec.Restart == RestartMode.OnFailure ? 5 : 0,
            },
            Isolation = spec.Isolation switch { IsolationMode.Process => "process", IsolationMode.HyperV => "hyperv", _ => "" },
            NetworkMode = spec.Network,
        };

        var created = await Client.Containers.CreateContainerAsync(new CreateContainerParameters
        {
            Image = spec.Image,
            Name = spec.Name.Length > 0 ? spec.Name : null!,
            Env = spec.Env.ToList(),
            ExposedPorts = spec.Ports.Select(p => p.ContainerKey).Distinct().ToDictionary(k => k, _ => new EmptyStruct()),
            HostConfig = host,
        }, ct);

        try
        {
            await Client.Containers.StartContainerAsync(created.ID, new ContainerStartParameters(), ct);
        }
        catch
        {
            // Don't leave a created-but-never-started container behind when the start is refused (port in use, bad isolation).
            try { await Client.Containers.RemoveContainerAsync(created.ID, new ContainerRemoveParameters { Force = true }, CancellationToken.None); }
            catch { /* best effort */ }
            throw;
        }
        return created.ID;
    }

    // ---- Interactive terminal ---------------------------------------------------------------------------------

    /// <summary>Opens a shell that stays running in the container, so folder changes and variables carry over.</summary>
    public async Task<TerminalSession> OpenTerminalAsync(string containerId, ShellKind shell, string? workingDirectory, CancellationToken ct = default)
    {
        var command = shell == ShellKind.PowerShell
            ? new[] { "powershell", "-NoLogo", "-NoProfile", "-NoExit", "-Command", "-" }
            : ["cmd", "/q", "/k"];
        var created = await Client.Exec.CreateContainerExecAsync(containerId, new ContainerExecCreateParameters
        {
            AttachStdin = true,
            AttachStdout = true,
            AttachStderr = true,
            TTY = false,
            Cmd = command,
            WorkingDir = string.IsNullOrWhiteSpace(workingDirectory) ? "" : workingDirectory,
        }, ct);
        var stream = await Client.Exec.StartContainerExecAsync(created.ID, new ContainerExecStartParameters { Detach = false, TTY = false }, ct);
        return new TerminalSession(stream);
    }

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

    // ---- Inspect, exec, files and stats (the per-container tabs) -----------------------------------------------

    /// <summary>What the Inspect tab shows, plus the raw JSON (with secret environment values masked).</summary>
    public async Task<(ContainerInfo Info, string RawJson)> InspectContainerDetailsAsync(string containerId, CancellationToken ct = default)
    {
        var response = await Client.Containers.InspectContainerAsync(containerId, ct);
        return (ContainerInspector.From(response), ContainerInspector.ToRawJson(response));
    }

    /// <summary>Runs one command inside a running container and waits for it to finish (60 s at most).</summary>
    public async Task<ExecResult> ExecAsync(string containerId, IList<string> command, string? workingDirectory = null, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));

        var created = await Client.Exec.CreateContainerExecAsync(containerId,
            new ContainerExecCreateParameters
            {
                AttachStdout = true,
                AttachStderr = true,
                TTY = false,
                Cmd = command,
                WorkingDir = string.IsNullOrWhiteSpace(workingDirectory) ? "" : workingDirectory,
            }, timeout.Token);

        using var stream = await Client.Exec.StartContainerExecAsync(created.ID,
            new ContainerExecStartParameters { Detach = false, TTY = false }, timeout.Token);
        var (output, error) = await stream.ReadOutputToEndAsync(timeout.Token);

        var inspect = await Client.Exec.InspectContainerExecAsync(created.ID, timeout.Token);
        return new ExecResult(output, error, (int)(inspect.ExitCode ?? 0));
    }

    /// <summary>Lists a folder inside a running Windows container (through its own cmd.exe).</summary>
    public async Task<IReadOnlyList<DirEntry>> ListDirectoryAsync(string containerId, string path, CancellationToken ct = default)
    {
        var result = await ExecAsync(containerId, ["cmd", "/c", "dir", "/a", "/-c", ContainerPath.Normalize(path)], null, ct);
        if (!result.Succeeded && DirListing.Parse(result.Output).Count == 0)
            throw new InvalidOperationException(result.Combined.Length > 0 ? result.Combined : result.ExitCode.ToString(CultureInfo.InvariantCulture));
        return DirListing.Parse(result.Output);
    }

    public async Task MakeDirectoryAsync(string containerId, string path, CancellationToken ct = default)
    {
        var result = await ExecAsync(containerId, ["cmd", "/c", "mkdir", ContainerPath.Normalize(path)], null, ct);
        if (!result.Succeeded) throw new InvalidOperationException(result.Combined);
    }

    /// <summary>Reads a file out of a container. Null when the path is a folder; <see cref="TarFile.TooLarge"/> when over the limit.</summary>
    public async Task<TarFile?> ReadFileAsync(string containerId, string path, long maxBytes, CancellationToken ct = default)
    {
        var archive = await Client.Containers.GetArchiveFromContainerAsync(containerId,
            new ContainerPathStatParameters { Path = ContainerPath.Normalize(path) }, false, ct);
        await using var stream = archive.Stream ?? Stream.Null;
        return TarFiles.ReadFirstFile(stream, maxBytes);
    }

    /// <summary>Streams a file from a container to <paramref name="destination"/> (for "Copy to this PC").</summary>
    public async Task DownloadFileAsync(string containerId, string path, Stream destination, CancellationToken ct = default)
    {
        var archive = await Client.Containers.GetArchiveFromContainerAsync(containerId,
            new ContainerPathStatParameters { Path = ContainerPath.Normalize(path) }, false, ct);
        await using var stream = archive.Stream ?? Stream.Null;
        TarFiles.CopyFirstFileTo(stream, destination);
    }

    /// <summary>Writes (or replaces) one file in a folder of the container.</summary>
    public async Task WriteFileAsync(string containerId, string directory, string fileName, byte[] content, CancellationToken ct = default)
    {
        await using var tar = TarFiles.CreateSingleFile(fileName, content);
        await Client.Containers.ExtractArchiveToContainerAsync(containerId,
            new CopyToContainerParameters { Path = ContainerPath.Normalize(directory) }, tar, ct);
    }

    /// <summary>Copies a ready-made tar stream (one file) into a folder of the container; used for uploads from this PC.</summary>
    public Task UploadAsync(string containerId, string directory, Stream tar, CancellationToken ct = default) =>
        Client.Containers.ExtractArchiveToContainerAsync(containerId,
            new CopyToContainerParameters { Path = ContainerPath.Normalize(directory) }, tar, ct);

    /// <summary>Live CPU, memory and network readings for one container. Cold; stops when the subscription is disposed.</summary>
    public IObservable<StatsSample> Stats(string containerId) =>
        Observable.Create<StatsSample>(async (observer, ct) =>
        {
            var sampler = new StatsSampler();
            try
            {
                await Client.Containers.GetContainerStatsAsync(containerId, new ContainerStatsParameters { Stream = true },
                    new InlineProgress<ContainerStatsResponse>(r => { if (sampler.Sample(r) is { } sample) observer.OnNext(sample); }), ct);
                if (!ct.IsCancellationRequested) observer.OnCompleted(); // the container stopped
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

    // ---- Logs and the host event timeline ----------------------------------------------------------------------

    /// <summary>
    /// Follows one container's log (recent lines first, then new ones), each parsed with its timestamp and severity.
    /// Cold: every subscription opens its own connection and closes it on dispose.
    /// </summary>
    public IObservable<LogLine> Logs(string containerId, string containerName, int tail = 100) =>
        Observable.Create<LogLine>(async (observer, ct) =>
        {
            try
            {
                await Client.Containers.GetContainerLogsAsync(
                    containerId,
                    new ContainerLogsParameters
                    {
                        ShowStdout = true,
                        ShowStderr = true,
                        Timestamps = true,
                        Follow = true,
                        Tail = tail.ToString(CultureInfo.InvariantCulture),
                    },
                    new InlineProgress<string>(line =>
                    {
                        if (line.Length > 0) observer.OnNext(LogParser.Parse(line, containerName));
                    }),
                    ct);
                if (!ct.IsCancellationRequested) observer.OnCompleted(); // the container stopped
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
    /// The engine's recent event history, newest first. Docker only keeps a short buffer, so this is not a full audit log.
    /// </summary>
    public async Task<IReadOnlyList<HostEvent>> GetRecentEventsAsync(CancellationToken ct = default)
    {
        var events = new List<HostEvent>();
        var now = DateTimeOffset.UtcNow;
        await Client.System.MonitorEventsAsync(
            new ContainerEventsParameters
            {
                Since = now.AddDays(-7).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                Until = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            },
            new InlineProgress<Message>(m => { if (ToHostEvent(m) is { } e) events.Add(e); }),
            ct);
        return events.OrderByDescending(e => e.Time).ToList();
    }

    /// <summary>New host events as they happen; reconnects every few seconds if the engine goes away. Never completes.</summary>
    public IObservable<HostEvent> HostEventStream() =>
        Observable.Defer(Events)
            .Select(ToHostEvent)
            .Where(e => e is not null)
            .Select(e => e!)
            .RetryWhen(errors => errors.SelectMany(_ => Observable.Timer(TimeSpan.FromSeconds(3))));

    public static HostEvent? ToHostEvent(Message m)
    {
        string? name = null, exitCode = null;
        m.Actor?.Attributes?.TryGetValue("name", out name);
        m.Actor?.Attributes?.TryGetValue("exitCode", out exitCode);
        var time = m.Time is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : DateTime.UtcNow;
        return HostEvents.From(m.Type, m.Action, name ?? m.Actor?.ID ?? "", exitCode, time);
    }

    private sealed class InlineProgress<T>(Action<T> onReport) : IProgress<T>
    {
        // Unlike Progress<T>, reports synchronously and in order instead of posting to a SynchronizationContext.
        public void Report(T value) => onReport(value);
    }

    public void Dispose() => Disconnect();
}
