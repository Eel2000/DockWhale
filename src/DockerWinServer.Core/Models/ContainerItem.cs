using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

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
