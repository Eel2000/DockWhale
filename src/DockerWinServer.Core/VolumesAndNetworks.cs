using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

/// <summary>One mount of a container, as the engine reports it.</summary>
/// <param name="Type">"volume" (a named Docker volume) or "bind" (a host folder).</param>
public sealed record MountItem(string Type, string Name, string Source, string Destination);

/// <summary>A named volume as the engine lists it (before sizes and users are attached).</summary>
public sealed record NamedVolume(string Name, string Mountpoint, DateTime? Created);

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

public enum VolumeFilterKind { All, Volumes, Binds, Unused }

public static class VolumeCatalog
{
    /// <summary>
    /// Combines the engine's named volumes with the bind mounts found on containers, and attaches which containers
    /// use each. Sizes are optional: the engine only reports them from its (slow) disk-usage call.
    /// </summary>
    public static IReadOnlyList<VolumeItem> Build(
        IEnumerable<NamedVolume> named,
        IReadOnlyDictionary<string, long> sizes,
        IReadOnlyList<ContainerItem> containers)
    {
        static IEnumerable<MountItem> MountsOf(ContainerItem c) => c.Mounts ?? [];

        var items = new List<VolumeItem>();

        foreach (var v in named.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
        {
            var users = containers
                .Where(c => MountsOf(c).Any(m => m.Type == "volume" && m.Name == v.Name))
                .Select(c => c.Name).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
            items.Add(new VolumeItem(v.Name, v.Mountpoint, false,
                sizes.TryGetValue(v.Name, out var size) ? size : null, string.Join(", ", users), users.Count, v.Created));
        }

        var bindSources = containers.SelectMany(MountsOf)
            .Where(m => m.Type == "bind" && !string.IsNullOrWhiteSpace(m.Source))
            .Select(m => m.Source)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase);

        foreach (var source in bindSources)
        {
            var users = containers
                .Where(c => MountsOf(c).Any(m => m.Type == "bind" && string.Equals(m.Source, source, StringComparison.OrdinalIgnoreCase)))
                .Select(c => c.Name).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
            items.Add(new VolumeItem(source, Strings.Volumes_BindInto.Fmt(string.Join(", ", users)), true, null,
                string.Join(", ", users), users.Count));
        }

        return items;
    }
}

/// <summary>A Docker network on the Windows host (NAT, transparent, L2 bridge, ...).</summary>
public sealed record NetworkItem(
    string Id,
    string Name,
    string Driver,
    string Subnet,
    string Gateway,
    int ContainerCount,
    string Note)
{
    public bool IsNat => Driver.Equals("nat", StringComparison.OrdinalIgnoreCase);
    public bool IsTransparent => Driver.Equals("transparent", StringComparison.OrdinalIgnoreCase);
    public bool IsL2Bridge => Driver.Equals("l2bridge", StringComparison.OrdinalIgnoreCase);

    public string ModeText => Driver.ToLowerInvariant() switch
    {
        "nat" => Strings.Network_Mode_Nat,
        "transparent" => Strings.Network_Mode_Transparent,
        "l2bridge" => Strings.Network_Mode_L2Bridge,
        "overlay" => Strings.Network_Mode_Overlay,
        "l2tunnel" => Strings.Network_Mode_L2Tunnel,
        _ => Driver,
    };

    public string SubnetText => Subnet.Length > 0 ? Subnet : Strings.Common_NotAvailable;
    public string GatewayText => Gateway.Length > 0 ? Gateway : Strings.Common_NotAvailable;
}

public enum NetworkFilterKind { All, Nat, Transparent, L2Bridge }

public static class NetworkCatalog
{
    /// <summary>The small grey line under a network's name: where it came from or what it is bound to.</summary>
    public static string Describe(string name, string? composeProject, string? boundAdapter)
    {
        if (!string.IsNullOrWhiteSpace(composeProject)) return Strings.Network_Note_Compose.Fmt(composeProject);
        if (name is "nat" or "none" or "host" or "bridge") return Strings.Network_Note_Default;
        if (!string.IsNullOrWhiteSpace(boundAdapter)) return Strings.Network_Note_Bound.Fmt(boundAdapter);
        return "";
    }
}
