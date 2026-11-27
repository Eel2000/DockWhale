using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;

namespace DockerWinServer.Core;

public sealed record EngineDetection(
    bool ServiceInstalled,
    string? ServiceStatus,
    string? ServiceBinaryPath,
    bool PipeAvailable,
    string? DockerCliPath,
    bool DockerDesktopDetected,
    bool ContainersFeatureLikely,
    string? EngineVersion)
{
    /// <summary>True when something that looks like a usable Docker engine is already on this machine.</summary>
    public bool HasExistingEngine => ServiceInstalled || PipeAvailable || DockerDesktopDetected;

    public bool ServiceStopped => ServiceInstalled && ServiceStatus != nameof(ServiceControllerStatus.Running);
}

[SupportedOSPlatform("windows")]
public static class EngineDetector
{
    public const string ServiceName = "docker";

    public static async Task<EngineDetection> DetectAsync(CancellationToken ct = default)
    {
        var services = ServiceController.GetServices();
        try
        {
            var docker = services.FirstOrDefault(s => s.ServiceName.Equals(ServiceName, StringComparison.OrdinalIgnoreCase));
            var desktop = services.Any(s => s.ServiceName.Equals("com.docker.service", StringComparison.OrdinalIgnoreCase))
                          || File.Exists(Path.Combine(
                              Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                              "Docker", "Docker", "Docker Desktop.exe"));

            var hasCompute = services.Any(s => s.ServiceName.Equals("vmcompute", StringComparison.OrdinalIgnoreCase));
            var hasHns = services.Any(s => s.ServiceName.Equals("hns", StringComparison.OrdinalIgnoreCase));

            var binary = docker is null ? null : ReadServiceBinaryPath();
            var version = binary is not null ? await TryGetVersionAsync(binary, ct) : null;

            return new EngineDetection(
                ServiceInstalled: docker is not null,
                ServiceStatus: docker?.Status.ToString(),
                ServiceBinaryPath: binary,
                PipeAvailable: File.Exists(@"\\.\pipe\docker_engine"),
                DockerCliPath: FindDockerCli(),
                DockerDesktopDetected: desktop,
                ContainersFeatureLikely: hasCompute && hasHns,
                EngineVersion: version);
        }
        finally
        {
            foreach (var s in services) s.Dispose();
        }
    }

    /// <summary>The registered service ImagePath looks like: "C:\Program Files\Docker\dockerd.exe" --run-service</summary>
    private static string? ReadServiceBinaryPath()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{ServiceName}");
            var raw = key?.GetValue("ImagePath")?.ToString();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            raw = raw.Trim();
            if (raw.StartsWith('"'))
            {
                var end = raw.IndexOf('"', 1);
                return end > 1 ? raw[1..end] : null;
            }
            var exe = raw.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return exe > 0 ? raw[..(exe + 4)] : raw;
        }
        catch
        {
            return null;
        }
    }

    public static string? FindDockerCli()
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(EngineInstaller.InstallDir);
        foreach (var dir in dirs)
        {
            try
            {
                var candidate = Path.Combine(dir, "docker.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { /* malformed PATH entry */ }
        }
        return null;
    }

    private static async Task<string?> TryGetVersionAsync(string dockerdPath, CancellationToken ct)
    {
        if (!File.Exists(dockerdPath)) return null;
        try
        {
            var (code, output, _) = await ProcessRunner.RunAsync(dockerdPath, ["--version"], ct, TimeSpan.FromSeconds(5));
            return code == 0 ? output.Trim() : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
