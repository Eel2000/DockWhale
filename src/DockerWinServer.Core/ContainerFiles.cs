using System.Formats.Tar;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core;

public sealed record DirEntry(string Name, bool IsDirectory, long? SizeBytes, DateTime? Modified)
{
    public string SizeText => IsDirectory || SizeBytes is null ? "" : ImageItem.FormatSize(SizeBytes.Value);
    public string TypeText => IsDirectory ? Resources.Strings.Type_Folder : Resources.Strings.Type_File;

    /// <summary>"Today", "Yesterday" or the date, like the mockup's Modified column.</summary>
    public string ModifiedText => Modified is { } m
        ? m.Date == DateTime.Today ? Resources.Strings.Time_Today
            : m.Date == DateTime.Today.AddDays(-1) ? Resources.Strings.Time_Yesterday
            : m.ToString("d MMM yyyy", CultureInfo.CurrentCulture)
        : "";
}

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

/// <summary>Windows path handling for paths inside a container (always backslashes, always a drive root).</summary>
public static partial class ContainerPath
{
    [GeneratedRegex(@"^[A-Za-z]:\\?$")]
    private static partial Regex DriveRoot();

    public static string Normalize(string path)
    {
        var p = path.Trim().Replace('/', '\\');
        return DriveRoot().IsMatch(p) ? p[..2] + "\\" : p;
    }

    public static bool IsRoot(string path) => DriveRoot().IsMatch(Normalize(path));

    public static string Combine(string directory, string name)
    {
        var dir = Normalize(directory);
        return dir.EndsWith('\\') ? dir + name : dir + "\\" + name;
    }

    public static string Parent(string path)
    {
        var p = Normalize(path).TrimEnd('\\');
        if (p.Length <= 2) return Normalize(p);              // "C:" -> "C:\"
        var slash = p.LastIndexOf('\\');
        return slash <= 2 ? p[..2] + "\\" : p[..slash];       // "C:\app" -> "C:\", "C:\app\x" -> "C:\app"
    }
}

public sealed record TarFile(string Name, byte[]? Content, bool TooLarge);

/// <summary>Single-file tar archives, which is how the engine copies files in and out of a container.</summary>
public static class TarFiles
{
    public static MemoryStream CreateSingleFile(string fileName, byte[] content)
    {
        var stream = new MemoryStream();
        using (var writer = new TarWriter(stream, TarEntryFormat.Pax, leaveOpen: true))
        {
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, fileName) { DataStream = new MemoryStream(content) });
        }
        stream.Position = 0;
        return stream;
    }

    /// <summary>Archive for a file read from a stream (for example a file chosen on this PC).</summary>
    public static MemoryStream CreateFromStream(string fileName, Stream content)
    {
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);
        return CreateSingleFile(fileName, buffer.ToArray());
    }

    /// <summary>Copies the first regular file's contents to <paramref name="destination"/> without loading it all into memory. Returns its name, or null when there was no file.</summary>
    public static string? CopyFirstFileTo(Stream tar, Stream destination)
    {
        using var reader = new TarReader(tar, leaveOpen: true);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
            entry.DataStream?.CopyTo(destination);
            return entry.Name;
        }
        return null;
    }

    /// <summary>The first regular file in the archive. Null when there is none (it was a folder). Large files are flagged, not loaded.</summary>
    public static TarFile? ReadFirstFile(Stream tar, long maxBytes)
    {
        using var reader = new TarReader(tar, leaveOpen: true);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
            if (entry.Length > maxBytes) return new TarFile(entry.Name, null, true);

            using var buffer = new MemoryStream();
            entry.DataStream?.CopyTo(buffer);
            return new TarFile(entry.Name, buffer.ToArray(), false);
        }
        return null;
    }
}

public static class TextFiles
{
    /// <summary>True when the bytes are valid UTF-8 text without control characters (so showing them in an editor is safe).</summary>
    public static bool TryDecode(byte[] bytes, out string text)
    {
        text = "";
        if (bytes.Contains((byte)0)) return false;
        try
        {
            var strict = new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true);
            text = strict.GetString(bytes);
            return true;
        }
        catch (System.Text.DecoderFallbackException)
        {
            return false;
        }
    }
}
