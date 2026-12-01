using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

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
