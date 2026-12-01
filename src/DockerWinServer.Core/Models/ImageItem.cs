using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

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
