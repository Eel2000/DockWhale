namespace DockerWinServer.Core.Dto;

/// <summary>One operating system and CPU build of a tag. A tag can offer several (Windows 2019 and 2022, Linux arm64...).</summary>
/// <param name="OsVersion">For Windows images, like "10.0.17763.5329"; empty for Linux.</param>
public sealed record HubPlatform(string Os, string Architecture, string OsVersion, long SizeBytes)
{
    public bool IsWindows => string.Equals(Os, "windows", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Windows build number (17763), or null when this is not a Windows image or the version is missing.</summary>
    public int? Build => IsWindows ? WindowsBuild.ParseBuild(OsVersion) : null;
}
