using System.Runtime.Versioning;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

public sealed record ComposeInfo(bool Available, string? Version, string? Detail)
{
    public static ComposeInfo Missing(string detail) => new(false, null, detail);
}

/// <summary>
/// Detects the Docker Compose v2 CLI plugin ('docker compose'). The legacy standalone docker-compose v1
/// is end-of-life and intentionally not supported.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ComposeDetector
{
    public static async Task<ComposeInfo> DetectAsync(CancellationToken ct = default)
    {
        var cli = EngineDetector.FindDockerCli();
        if (cli is null)
            return ComposeInfo.Missing(Strings.Compose_Detect_NoCli);

        try
        {
            var (code, output, error) = await ProcessRunner.RunAsync(
                cli, ["compose", "version", "--short"], ct, TimeSpan.FromSeconds(10));
            if (code == 0 && output.Trim().Length > 0)
                return new ComposeInfo(true, output.Trim().TrimStart('v'), null);

            return ComposeInfo.Missing(error.Trim().Length > 0 ? error.Trim() : Strings.Compose_Detect_NoPlugin);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return ComposeInfo.Missing(ex.Message);
        }
    }
}
