using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

/// <summary>One mount of a container, as the engine reports it.</summary>
/// <param name="Type">"volume" (a named Docker volume) or "bind" (a host folder).</param>
public sealed record MountItem(string Type, string Name, string Source, string Destination);
