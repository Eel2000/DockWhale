using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

public sealed record ContainerItem(
    string Id,
    string Name,
    string Image,
    string State,
    string Status,
    string Ports,
    DateTime Created,
    string Project = "",
    string Isolation = "",
    Compat Compat = Compat.Unknown,
    string ImageId = "",
    string Uptime = "",
    string ImageOsVersion = "",
    IReadOnlyList<MountItem>? Mounts = null)
{
    public string ShortId => Id.Length > 12 ? Id[..12] : Id;
    public bool IsRunning => string.Equals(State, "running", StringComparison.OrdinalIgnoreCase);

    public ContainerStateKind StateKind => WindowsBuild.Classify(State, Status, Compat);

    public string StateText => StateKind switch
    {
        ContainerStateKind.Running => Strings.State_Running,
        ContainerStateKind.Restarting => Strings.State_Restarting,
        ContainerStateKind.Failed => Strings.State_Failed,
        _ => Strings.State_Stopped,
    };

    public string IsolationText => Isolation switch
    {
        "process" => Strings.Isolation_Process,
        "hyperv" => Strings.Isolation_HyperV,
        _ => "",
    };

    public string CompatText => Compat switch
    {
        Compat.Matches => Strings.Compat_Matches,
        Compat.HyperV => Strings.Compat_HyperV,
        Compat.Mismatch => Strings.Compat_Mismatch,
        _ => "",
    };

    public string UptimeText => Uptime.Length > 0 ? Uptime : Strings.Common_NotAvailable;

    // Visual state for pills: bound to style classes (Pill.running / .restarting / .stopped / .failed ...)
    public bool IsStateRunning => StateKind == ContainerStateKind.Running;
    public bool IsStateRestarting => StateKind == ContainerStateKind.Restarting;
    public bool IsStateStopped => StateKind == ContainerStateKind.Stopped;
    public bool IsStateFailed => StateKind == ContainerStateKind.Failed;
    public bool IsCompatMatches => Compat == Compat.Matches;
    public bool IsCompatHyperV => Compat == Compat.HyperV;
    public bool IsCompatMismatch => Compat == Compat.Mismatch;
    public bool HasCompat => Compat != Compat.Unknown;
}

public sealed record ImageItem(
    string Id,
    string Repository,
    string Tag,
    long SizeBytes,
    DateTime Created,
    string OsVersion = "",
    ImageRuns Runs = ImageRuns.NotApplicable,
    string UsedBy = "")
{
    public string ShortId => Id.StartsWith("sha256:") && Id.Length > 19 ? Id[7..19] : Id;
    public string SizeText => FormatSize(SizeBytes);

    /// <summary>Name as shown in the design: repository and tag together, e.g. "mssql/server:2022-ltsc2022".</summary>
    public string FullName => string.IsNullOrEmpty(Tag) ? Repository : $"{Repository}:{Tag}";

    public string BuildText => OsVersion.Length > 0 ? OsVersion : Strings.Common_NotAvailable;
    public string UsedByText => UsedBy.Length > 0 ? Strings.Images_UsedBy.Fmt(UsedBy) : Strings.Images_NotUsed;

    public string RunsText => Runs switch
    {
        ImageRuns.SameBuild => Strings.Runs_SameBuild,
        ImageRuns.NeedsHyperV => Strings.Runs_NeedsHyperV,
        ImageRuns.Unsupported => Strings.Runs_Unsupported,
        _ => Strings.Common_NotAvailable,
    };

    /// <summary>What this image's build means on the given host (empty when the build is not known).</summary>
    public string AdviceText(int? hostBuild) => ImageAdvice.For(Runs, WindowsBuild.ParseBuild(OsVersion), hostBuild);

    public bool IsRunsSame => Runs == ImageRuns.SameBuild;
    public bool IsRunsNeedsHyperV => Runs == ImageRuns.NeedsHyperV;
    public bool IsRunsUnsupported => Runs == ImageRuns.Unsupported;
    public bool HasRuns => Runs != ImageRuns.NotApplicable;

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.##} {units[unit]}";
    }
}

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

public enum CheckStatus { Ok, Warning, Error }

public sealed record ReadinessCheck(string Name, CheckStatus Status, string Detail, string? Fix = null)
{
    public bool IsOk => Status == CheckStatus.Ok;
    public bool IsWarning => Status == CheckStatus.Warning;
    public bool IsError => Status == CheckStatus.Error;
    public bool HasFix => Status != CheckStatus.Ok && !string.IsNullOrEmpty(Fix);

    /// <summary>Badge text on the Health screen: Ready / Needs attention / Failed.</summary>
    public string BadgeText => Status switch
    {
        CheckStatus.Ok => Strings.Health_Ready,
        CheckStatus.Warning => Strings.Health_Attention,
        _ => Strings.Health_Failed,
    };
}
