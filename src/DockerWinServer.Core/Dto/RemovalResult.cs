namespace DockerWinServer.Core.Dto;

/// <summary>How removing the Docker engine went. <paramref name="Message"/> is shown to the user either way.</summary>
public sealed record RemovalResult(bool Success, string Message);
