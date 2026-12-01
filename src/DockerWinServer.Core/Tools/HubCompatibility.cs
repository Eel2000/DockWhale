namespace DockerWinServer.Core.Tools;

/// <summary>Whether a Docker Hub tag can run on this server, from the Windows builds it offers.</summary>
public static class HubCompatibility
{
    /// <summary>
    /// The best outcome among the tag's Windows platforms: same build runs with process isolation, an older build needs
    /// Hyper-V, a newer one cannot run. <see cref="ImageRuns.NotApplicable"/> means no Windows platform (a Linux image) or an unknown host.
    /// </summary>
    public static ImageRuns Evaluate(HubTag tag, int? hostBuild)
    {
        var results = tag.Platforms
            .Where(p => p.IsWindows)
            .Select(p => WindowsBuild.Runs(p.Os, p.OsVersion, hostBuild))
            .ToList();

        if (results.Contains(ImageRuns.SameBuild)) return ImageRuns.SameBuild;
        if (results.Contains(ImageRuns.NeedsHyperV)) return ImageRuns.NeedsHyperV;
        if (results.Contains(ImageRuns.Unsupported)) return ImageRuns.Unsupported;
        return ImageRuns.NotApplicable;
    }

    public static bool HasWindows(HubTag tag) => tag.Platforms.Any(p => p.IsWindows);

    /// <summary>"Windows Server 2019, Windows Server 2022", or "Linux" for a Linux-only tag.</summary>
    public static string PlatformText(HubTag tag)
    {
        var windows = tag.Platforms.Where(p => p.IsWindows && p.Build is not null)
            .Select(p => WindowsReleases.Name(p.Build!.Value)).Distinct().ToList();
        if (windows.Count > 0) return string.Join(", ", windows);
        return tag.Platforms.Count > 0 ? "Linux" : "";
    }
}
