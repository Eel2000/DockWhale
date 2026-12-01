using System.Formats.Tar;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Models;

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
