using Docker.DotNet.Models;

namespace DockerWinServer.Core.Tools;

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
