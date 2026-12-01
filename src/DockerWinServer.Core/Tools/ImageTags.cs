using System.Globalization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static class ImageTags
{
    /// <summary>
    /// The Windows build an official image tag is made for ("ltsc2022" → 20348), or null when the tag does not say.
    /// Only a hint: the real build is known once the image is pulled.
    /// </summary>
    public static int? WindowsBuild(string tag)
    {
        var t = tag.ToLowerInvariant();
        if (t.Contains("ltsc2025")) return 26100;
        if (t.Contains("ltsc2022")) return 20348;
        if (t.Contains("ltsc2019") || t.Contains("1809")) return 17763;
        if (t.Contains("ltsc2016") || t.Contains("1607")) return 14393;
        return null;
    }
}
