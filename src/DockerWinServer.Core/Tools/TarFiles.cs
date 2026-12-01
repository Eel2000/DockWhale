using System.Formats.Tar;
using TarFile = DockerWinServer.Core.Dto.TarFile;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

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
