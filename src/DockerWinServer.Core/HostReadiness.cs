using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;

namespace DockerWinServer.Core;

/// <summary>
/// First-run diagnostics for a Windows host. This is the seed of the Engine Setup Assistant:
/// each failed check carries a human-readable fix that a later milestone can automate.
/// </summary>
[SupportedOSPlatform("windows")]
public static class HostReadiness
{
    // Windows Server 2019 = 17763, 2022 = 20348, 2025 = 26100
    private const int MinSupportedBuild = 17763;

    public static IReadOnlyList<ReadinessCheck> Run()
    {
        var checks = new List<ReadinessCheck>();
        checks.Add(CheckOsBuild());
        checks.Add(CheckService("docker", "Docker Engine service",
            "Install the Docker Engine and register the 'docker' service (dockerd --register-service)."));
        checks.Add(CheckService("vmcompute", "Host Compute Service (vmcompute)",
            "Enable the 'Containers' Windows feature and reboot: Install-WindowsFeature Containers"));
        checks.Add(CheckService("hns", "Host Network Service (hns)",
            "Enable the 'Containers' Windows feature and reboot: Install-WindowsFeature Containers"));
        checks.Add(CheckPipe());
        return checks;
    }

    /// <summary>The host build number is what image os.version must match for process isolation.</summary>
    public static string HostOsVersion()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = key?.GetValue("CurrentBuildNumber")?.ToString();
            var ubr = key?.GetValue("UBR")?.ToString();
            return build is null ? Environment.OSVersion.VersionString : $"10.0.{build}.{ubr ?? "0"}";
        }
        catch
        {
            return Environment.OSVersion.VersionString;
        }
    }

    private static ReadinessCheck CheckOsBuild()
    {
        var product = "Windows";
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            product = key?.GetValue("ProductName")?.ToString() ?? product;
        }
        catch { /* best effort */ }

        var build = Environment.OSVersion.Version.Build;
        var version = HostOsVersion();
        return build >= MinSupportedBuild
            ? new("Operating system", CheckStatus.Ok, $"{product} (build {version})")
            : new("Operating system", CheckStatus.Error,
                $"{product} (build {version}) is older than Windows Server 2019.",
                "Windows containers need Windows Server 2019 or later.");
    }

    private static ReadinessCheck CheckService(string serviceName, string label, string fix)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            var status = sc.Status; // throws if the service does not exist
            return status == ServiceControllerStatus.Running
                ? new(label, CheckStatus.Ok, "Running")
                : new(label, CheckStatus.Warning, $"Installed but {status}",
                    $"Start it: Start-Service {serviceName}");
        }
        catch (InvalidOperationException)
        {
            return new(label, CheckStatus.Error, "Not installed", fix);
        }
    }

    private static ReadinessCheck CheckPipe()
    {
        var exists = File.Exists(@"\\.\pipe\docker_engine");
        return exists
            ? new("Docker API pipe", CheckStatus.Ok, @"\\.\pipe\docker_engine is available")
            : new("Docker API pipe", CheckStatus.Error, @"\\.\pipe\docker_engine not found",
                "Start the docker service, and make sure your account is in the 'docker-users' group (or is an administrator).");
    }
}
