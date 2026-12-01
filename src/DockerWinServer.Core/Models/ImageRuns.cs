using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Models;

/// <summary>How an image's Windows build relates to the host that would run it.</summary>
public enum ImageRuns
{
    /// <summary>Not a Windows image (or build unknown): the build rule does not apply.</summary>
    NotApplicable,
    /// <summary>Same build as the host: runs with process isolation.</summary>
    SameBuild,
    /// <summary>Older than the host: only runs under Hyper-V isolation.</summary>
    NeedsHyperV,
    /// <summary>Newer than the host: cannot run here at all.</summary>
    Unsupported,
}
