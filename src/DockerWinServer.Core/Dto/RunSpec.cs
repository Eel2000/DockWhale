using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

/// <summary>Everything the "Run a container" form collects, already parsed and checked.</summary>
public sealed record RunSpec(
    string Image,
    string Name,
    IReadOnlyList<PortMapping> Ports,
    IReadOnlyList<VolumeMapping> Volumes,
    IReadOnlyList<string> Env,
    RestartMode Restart,
    IsolationMode Isolation,
    string Network);
