using Docker.DotNet.Models;

namespace DockerWinServer.Core.Tools;

/// <summary>Turns the engine's stats stream into samples. Stateful: the network rate needs the previous reading.</summary>
public sealed class StatsSampler
{
    private double? _previousNetwork;
    private DateTime? _previousRead;

    public StatsSample? Sample(ContainerStatsResponse r)
    {
        if (r.Read == default) return null;

        var windows = string.Equals(r.OSType, "windows", StringComparison.OrdinalIgnoreCase);
        var cpuNow = r.CPUStats?.CPUUsage?.TotalUsage ?? 0;
        var cpuPrev = r.PreCPUStats?.CPUUsage?.TotalUsage ?? 0;

        double cpu;
        uint cores;
        if (windows)
        {
            cores = r.NumProcs;
            cpu = r.PreRead == default ? 0 : StatsMath.WindowsCpuPercent(cpuPrev, cpuNow, r.PreRead, r.Read, cores);
        }
        else
        {
            cores = r.CPUStats?.OnlineCPUs ?? 1;
            cpu = StatsMath.LinuxCpuPercent(cpuPrev, cpuNow, r.PreCPUStats?.SystemUsage ?? 0, r.CPUStats?.SystemUsage ?? 0, cores);
        }

        var memory = (long)(r.MemoryStats?.PrivateWorkingSet ?? r.MemoryStats?.Usage ?? 0);
        var limit = (long)(r.MemoryStats?.Limit ?? 0);

        double network = r.Networks?.Values.Sum(n => (double)n.RxBytes + n.TxBytes) ?? 0;
        var rate = _previousNetwork is { } before && _previousRead is { } at
            ? StatsMath.Rate(before, network, r.Read - at)
            : 0;
        _previousNetwork = network;
        _previousRead = r.Read;

        return new StatsSample(r.Read.ToUniversalTime(), cpu, memory, limit, rate, cores);
    }
}
