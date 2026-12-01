using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>Names for Windows build numbers, so messages say "Windows Server 2022" instead of "20348".</summary>
public static class WindowsReleases
{
    /// <summary>The product name for a build, or "Windows build N" when it is not a known server release.</summary>
    public static string Name(int build) => build switch
    {
        14393 => "Windows Server 2016",
        17763 => "Windows Server 2019",
        20348 => "Windows Server 2022",
        26100 => "Windows Server 2025",
        _ => Strings.Windows_BuildN.Fmt(build),
    };

    /// <summary>The tag suffix Microsoft's official images use for a build ("ltsc2022"), or null when there is none.</summary>
    public static string? LtscTag(int build) => build switch
    {
        14393 => "ltsc2016",
        17763 => "ltsc2019",
        20348 => "ltsc2022",
        26100 => "ltsc2025",
        _ => null,
    };
}
