using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

/// <summary>A volume or a bind mount, as one row of the Volumes screen.</summary>
public sealed record VolumeItem(
    string Name,
    string Location,
    bool IsBind,
    long? SizeBytes,
    string UsedBy,
    int UsedByCount,
    DateTime? Created = null)
{
    /// <summary>Safe to delete or prune: a named volume no container uses. Bind mounts are host folders, never removed here.</summary>
    public bool IsUnused => !IsBind && UsedByCount == 0;

    public string TypeText => IsBind ? Strings.Volume_TypeBind : Strings.Volume_TypeVolume;
    public string SizeText => SizeBytes is { } s and >= 0 ? ImageItem.FormatSize(s) : Strings.Common_NotAvailable;
    public string UsedByText => UsedBy.Length > 0 ? UsedBy : Strings.Volumes_NotUsed;
}
