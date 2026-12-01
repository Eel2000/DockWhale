using Docker.DotNet.Models;

namespace DockerWinServer.Core.Models;

/// <summary>One reading of a container's resource use.</summary>
public sealed record StatsSample(DateTime Time, double CpuPercent, long MemoryBytes, long MemoryLimitBytes, double NetworkBytesPerSecond, uint Cores);
