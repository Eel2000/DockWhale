using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

/// <summary>A named volume as the engine lists it (before sizes and users are attached).</summary>
public sealed record NamedVolume(string Name, string Mountpoint, DateTime? Created);
