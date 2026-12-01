using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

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
