using System.Formats.Tar;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

/// <summary>Reads the output of <c>cmd /c dir /a /-c</c>: the only way to list a Windows container's folder through the engine.</summary>
public static partial class DirListing
{
    // "11/28/2026  08:02 AM            462848 Shop.Api.dll"   /   "11/30/2026  09:15 AM    <DIR>          uploads"
    [GeneratedRegex(@"^(?<date>\d{1,4}[/.\-]\d{1,2}[/.\-]\d{1,4})\s+(?<time>\d{1,2}:\d{2}(?::\d{2})?(?:\s*[AaPp]\.?[Mm]\.?)?)\s+(?<kind><DIR>|<JUNCTION>|<SYMLINKD>|<SYMLINK>|[\d,]+)\s+(?<name>.+?)\s*$")]
    private static partial Regex Line();

    [GeneratedRegex(@"\s+\[.*\]$")]
    private static partial Regex LinkTarget();

    public static IReadOnlyList<DirEntry> Parse(string output)
    {
        var entries = new List<DirEntry>();
        foreach (var raw in output.Split('\n'))
        {
            if (Line().Match(raw.TrimEnd('\r')) is not { Success: true } m) continue;

            var name = m.Groups["name"].Value;
            if (name is "." or "..") continue;

            var kind = m.Groups["kind"].Value;
            var isDir = kind.StartsWith('<'); // folder, junction or directory symlink
            if (isDir) name = LinkTarget().Replace(name, "");

            long? size = null;
            if (!isDir && long.TryParse(kind.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var s)) size = s;

            var stamp = $"{m.Groups["date"].Value} {m.Groups["time"].Value}";
            DateTime? modified = DateTime.TryParse(stamp, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out var d)
                || DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : null;

            entries.Add(new DirEntry(name, isDir, size, modified));
        }

        return entries
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
