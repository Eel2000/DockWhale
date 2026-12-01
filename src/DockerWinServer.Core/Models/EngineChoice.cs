using System.Text.Json;

namespace DockerWinServer.Core.Models;

public enum EngineChoice
{
    None,
    /// <summary>User chose to use a Docker engine that was already on the machine.</summary>
    Existing,
    /// <summary>The app installed the engine for the user.</summary>
    Installed,
    /// <summary>User dismissed the wizard (for example to connect to a remote endpoint).</summary>
    Skipped,
}
