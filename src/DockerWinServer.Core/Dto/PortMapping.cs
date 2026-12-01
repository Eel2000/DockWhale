using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

/// <summary>One published port. An empty <see cref="HostPort"/> lets the engine choose a free one.</summary>
public sealed record PortMapping(string HostPort, string ContainerPort, string Protocol = "tcp")
{
    public string ContainerKey => $"{ContainerPort}/{Protocol}";
}
