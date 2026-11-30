using Docker.DotNet.Models;

namespace DockerWinServer.Core;

/// <summary>One reading of a container's resource use.</summary>
public sealed record StatsSample(DateTime Time, double CpuPercent, long MemoryBytes, long MemoryLimitBytes, double NetworkBytesPerSecond, uint Cores);

public static class StatsMath
{
    /// <summary>
    /// Windows containers report CPU time in 100 ns units. The share of the whole machine used is the time consumed divided
    /// by the time available across all processors, which is what "docker stats" shows.
    /// </summary>
    public static double WindowsCpuPercent(ulong previousTotal, ulong currentTotal, DateTime previousRead, DateTime currentRead, uint processors)
    {
        if (processors == 0 || currentTotal < previousTotal) return 0;
        var elapsed = (currentRead - previousRead).Ticks; // a tick is also 100 ns
        if (elapsed <= 0) return 0;
        return Math.Clamp((currentTotal - previousTotal) / ((double)elapsed * processors) * 100, 0, 100);
    }

    /// <summary>Linux containers: container CPU time over system CPU time, scaled by the number of CPUs.</summary>
    public static double LinuxCpuPercent(ulong previousTotal, ulong currentTotal, ulong previousSystem, ulong currentSystem, uint onlineCpus)
    {
        if (currentTotal < previousTotal || currentSystem <= previousSystem) return 0;
        var cpus = Math.Max(1u, onlineCpus);
        return Math.Clamp((double)(currentTotal - previousTotal) / (currentSystem - previousSystem) * cpus * 100, 0, cpus * 100d);
    }

    /// <summary>Bytes per second between two cumulative counters; never negative (counters reset when a container restarts).</summary>
    public static double Rate(double previousBytes, double currentBytes, TimeSpan elapsed)
        => elapsed <= TimeSpan.Zero || currentBytes < previousBytes ? 0 : (currentBytes - previousBytes) / elapsed.TotalSeconds;
}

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
