using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;

namespace DockerWinServer.Core.Dto;

public sealed record EngineDetection(
    bool ServiceInstalled,
    string? ServiceStatus,
    string? ServiceBinaryPath,
    bool PipeAvailable,
    string? DockerCliPath,
    bool DockerDesktopDetected,
    bool ContainersFeatureLikely,
    string? EngineVersion)
{
    /// <summary>True when something that looks like a usable Docker engine is already on this machine.</summary>
    public bool HasExistingEngine => ServiceInstalled || PipeAvailable || DockerDesktopDetected;

    public bool ServiceStopped => ServiceInstalled && ServiceStatus != nameof(ServiceControllerStatus.Running);
}
