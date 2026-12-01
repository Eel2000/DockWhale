using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>
/// Recognises the engine's "this image was built for another Windows version" errors, which are the most common
/// failure on Windows Server, and explains them with the server names and what to do.
/// </summary>
public static partial class WindowsVersionErrors
{
    // "a Windows version 10.0.20348-based image is incompatible with a 10.0.17763 host"
    [GeneratedRegex(@"Windows version \d+\.\d+\.(?<image>\d+)(?:\.\d+)?-based image is incompatible with a \d+\.\d+\.(?<host>\d+)(?:\.\d+)? host", RegexOptions.IgnoreCase)]
    private static partial Regex Incompatible();

    /// <summary>The plain-words explanation, or null when the text is some other error.</summary>
    public static string? TryDescribe(string? raw)
    {
        var text = raw ?? "";

        if (Incompatible().Match(text) is { Success: true } m
            && int.TryParse(m.Groups["image"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var image)
            && int.TryParse(m.Groups["host"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var host))
        {
            var imageName = WindowsReleases.Name(image);
            var hostName = WindowsReleases.Name(host);
            return WindowsReleases.LtscTag(host) is { } tag
                ? Strings.Err_WindowsVersion.Fmt(imageName, hostName, tag)
                : Strings.Err_WindowsVersionNoTag.Fmt(imageName, hostName);
        }

        if (text.Contains("container operating system does not match the host operating system", StringComparison.OrdinalIgnoreCase))
            return Strings.Err_OsMismatch;

        return null;
    }
}
