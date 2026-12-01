using System.Globalization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>The sentence explaining what an image build means on this host (shared by the image list and the pull panel).</summary>
public static class ImageAdvice
{
    public static string For(ImageRuns runs, int? imageBuild, int? hostBuild) => runs switch
    {
        ImageRuns.NeedsHyperV => Strings.Images_Detail_NeedsHyperV.Fmt(imageBuild, hostBuild),
        ImageRuns.Unsupported => Strings.Images_Detail_Unsupported.Fmt(imageBuild, hostBuild),
        ImageRuns.SameBuild => Strings.Images_Detail_Ok.Fmt(imageBuild),
        _ => "",
    };

    /// <summary>The advice for an official Windows tag against this host, or "" when the tag does not name a build.</summary>
    public static string ForTag(string tag, int? hostBuild)
    {
        if (ImageTags.WindowsBuild(tag) is not { } build) return "";
        var runs = WindowsBuild.Runs("windows", $"10.0.{build}.0", hostBuild);
        return For(runs, build, hostBuild);
    }
}
