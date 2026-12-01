namespace DockerWinServer.Core.Dto;

/// <summary>One tag of a Docker Hub repository with the platforms it contains.</summary>
public sealed record HubTag(string Name, DateTime? UpdatedUtc, long SizeBytes, IReadOnlyList<HubPlatform> Platforms);
