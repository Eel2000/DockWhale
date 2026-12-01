using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

/// <summary>A tag as shown in the Docker Hub list, with whether it can run on this server.</summary>
/// <param name="Runs">The best outcome among the tag's Windows platforms; <see cref="ImageRuns.NotApplicable"/> for Linux or an unknown host.</param>
public sealed record HubTagRow(HubTag Tag, ImageRuns Runs, bool HostKnown)
{
    public string Name => Tag.Name;
    public string PlatformText => HubCompatibility.PlatformText(Tag);

    public string SizeText => Tag.SizeBytes > 0 ? ImageItem.FormatSize(Tag.SizeBytes) : "";

    public string UpdatedText => Tag.UpdatedUtc is { } d ? Strings.Hub_Updated.Fmt(d.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture)) : "";

    public bool IsWindows => HubCompatibility.HasWindows(Tag);
    public bool IsRunsHere => Runs == ImageRuns.SameBuild;
    public bool IsNeedsHyperV => Runs == ImageRuns.NeedsHyperV;
    public bool IsTooNew => Runs == ImageRuns.Unsupported;
    public bool IsLinux => !IsWindows && Tag.Platforms.Count > 0;
    public bool IsUnknown => IsWindows && !HostKnown;

    public string RunsText => IsRunsHere ? Strings.Hub_RunsHere
        : IsNeedsHyperV ? Strings.Hub_NeedsHyperV
        : IsTooNew ? Strings.Hub_TooNew
        : IsLinux ? Strings.Hub_LinuxOnly
        : Strings.Hub_UnknownCompat;
}
