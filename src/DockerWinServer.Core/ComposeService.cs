using System.Text.Json;

namespace DockerWinServer.Core;

public sealed record StackItem(string Name, string Status, string ConfigFiles)
{
    public bool IsRunning => Status.StartsWith("running", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Runs Docker Compose through the official 'docker compose' CLI plugin.</summary>
public sealed class ComposeService
{
    private readonly string _dockerCli;
    private readonly IReadOnlyDictionary<string, string>? _environment;

    /// <param name="dockerCli">Path to docker.exe.</param>
    /// <param name="endpoint">The engine endpoint the app is connected to; passed on as DOCKER_HOST when it isn't the default pipe.</param>
    public ComposeService(string dockerCli, string? endpoint = null)
    {
        _dockerCli = dockerCli;
        var host = ToDockerHost(endpoint);
        _environment = host is null ? null : new Dictionary<string, string> { ["DOCKER_HOST"] = host };
    }

    /// <summary>Docker.DotNet writes npipe://./pipe/x; the Docker CLI expects npipe:////./pipe/x. Null = use the CLI default.</summary>
    public static string? ToDockerHost(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || string.Equals(endpoint, DockerService.DefaultPipe, StringComparison.OrdinalIgnoreCase))
            return null;
        return endpoint.StartsWith("npipe://./", StringComparison.OrdinalIgnoreCase)
            ? "npipe:////./" + endpoint["npipe://./".Length..]
            : endpoint;
    }

    public async Task<IReadOnlyList<StackItem>> ListAsync(CancellationToken ct = default)
    {
        var (code, output, error) = await ProcessRunner.RunAsync(
            _dockerCli, ["compose", "ls", "--all", "--format", "json"], ct,
            TimeSpan.FromSeconds(30), environment: _environment);
        if (code != 0) throw new ProcessFailedException(code, error.Trim());
        return ParseList(output);
    }

    public static IReadOnlyList<StackItem> ParseList(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];

        return doc.RootElement.EnumerateArray()
            .Select(e => new StackItem(
                e.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "",
                e.TryGetProperty("Status", out var s) ? s.GetString() ?? "" : "",
                e.TryGetProperty("ConfigFiles", out var c) ? c.GetString() ?? "" : ""))
            .Where(s => s.Name.Length > 0)
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>docker compose up -d for a compose file. Streams the command output line by line.</summary>
    public IObservable<string> Up(string composeFile)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(composeFile));
        return ProcessRunner.Stream(_dockerCli,
            ["compose", "--ansi", "never", "--progress", "plain", "-f", composeFile, "up", "-d"],
            dir, _environment);
    }

    /// <summary>docker compose down for a running project. Volumes are kept unless explicitly requested.</summary>
    public IObservable<string> Down(string projectName, bool removeVolumes = false)
    {
        List<string> args = ["compose", "--ansi", "never", "--progress", "plain", "-p", projectName, "down"];
        if (removeVolumes) args.Add("--volumes");
        return ProcessRunner.Stream(_dockerCli, args, null, _environment);
    }
}
