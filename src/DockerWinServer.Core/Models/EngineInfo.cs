using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

public sealed record EngineInfo(
    string Version,
    string ApiVersion,
    string OperatingSystem,
    string KernelVersion,
    string Isolation,
    int ContainersRunning,
    int ContainersTotal,
    int Images,
    string HostName = "",
    int? HostBuild = null,
    string DataRoot = "",
    bool SwarmActive = false)
{
    public string ContainersSummary => Strings.Engine_ContainersSummary.Fmt(ContainersRunning, ContainersTotal);

    /// <summary>Engine host OS without the trailing "(windows/amd64)" and edition detail, e.g. "Windows Server 2022".</summary>
    public string HostOsName
    {
        get
        {
            var text = OperatingSystem;
            var cut = text.IndexOf(" Datacenter", StringComparison.OrdinalIgnoreCase);
            if (cut < 0) cut = text.IndexOf(" Standard", StringComparison.OrdinalIgnoreCase);
            if (cut < 0) cut = text.IndexOf(" Version", StringComparison.OrdinalIgnoreCase);
            if (cut < 0) cut = text.IndexOf(" (", StringComparison.Ordinal);
            return cut > 0 ? text[..cut] : text;
        }
    }

    /// <summary>"Windows Server 2022 · build 20348.2762" for the host chip.</summary>
    public string HostSummary
    {
        get
        {
            var build = WindowsBuild.ParseOsBuildFull(OperatingSystem) ?? WindowsBuild.ParseKernelFull(KernelVersion);
            return build is null ? HostOsName : Strings.Host_Summary.Fmt(HostOsName, build);
        }
    }

    /// <summary>"Moby 28.1" style label for the status line next to the engine indicator.</summary>
    public string ShortVersion => Version.Split('.') is { Length: >= 2 } p ? $"{p[0]}.{p[1]}" : Version;
}
