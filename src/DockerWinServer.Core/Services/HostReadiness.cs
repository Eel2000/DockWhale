using System.Runtime.Versioning;
using System.ServiceProcess;
using DockerWinServer.Core.Resources;
using Microsoft.Win32;

namespace DockerWinServer.Core.Services;

/// <summary>
/// First-run diagnostics for a Windows host. This is the seed of the Engine Setup Assistant:
/// each failed check carries a human-readable fix that a later milestone can automate.
/// </summary>
[SupportedOSPlatform("windows")]
public static class HostReadiness
{
    // Windows Server 2019 = 17763, 2022 = 20348, 2025 = 26100
    private const int MinSupportedBuild = 17763;
    private const string PipePath = @"\\.\pipe\docker_engine";

    public static IReadOnlyList<ReadinessCheck> Run() =>
    [
        CheckOsBuild(),
        CheckService("docker", Strings.Readiness_Docker_Name, Strings.Readiness_Docker_Fix),
        CheckService("vmcompute", Strings.Readiness_Compute_Name, Strings.Readiness_Containers_Fix),
        CheckService("hns", Strings.Readiness_Hns_Name, Strings.Readiness_Containers_Fix),
        CheckPipe(),
    ];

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
        var name = Strings.Readiness_Os_Name;
        return build >= MinSupportedBuild
            ? new(name, CheckStatus.Ok, Strings.Readiness_Os_Ok.Fmt(product, version))
            : new(name, CheckStatus.Error, Strings.Readiness_Os_TooOld.Fmt(product, version), Strings.Readiness_Os_TooOldFix);
    }

    private static ReadinessCheck CheckService(string serviceName, string label, string fix)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            var status = sc.Status; // throws if the service does not exist
            return status == ServiceControllerStatus.Running
                ? new(label, CheckStatus.Ok, Strings.Readiness_Service_Running)
                : new(label, CheckStatus.Warning, Strings.Readiness_Service_NotRunning.Fmt(status),
                    Strings.Readiness_Service_StartFix.Fmt(serviceName));
        }
        catch (InvalidOperationException)
        {
            return new(label, CheckStatus.Error, Strings.Readiness_Service_NotInstalled, fix);
        }
    }

    private static ReadinessCheck CheckPipe()
    {
        var name = Strings.Readiness_Connection_Name;
        return File.Exists(PipePath)
            ? new(name, CheckStatus.Ok, Strings.Readiness_Connection_Ok)
            : new(name, CheckStatus.Error, Strings.Readiness_Connection_Missing, Strings.Readiness_Connection_Fix);
    }
}
