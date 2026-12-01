namespace DockerWinServer.Core.Dto;

/// <summary>One page of results from Docker Hub.</summary>
/// <param name="Total">How many results Docker Hub says exist in all, across pages.</param>
public sealed record HubPage<T>(IReadOnlyList<T> Items, int Total, bool HasMore);
