using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static class RestartLoop
{
    /// <summary>
    /// A container that died with a non-zero exit code <paramref name="threshold"/> or more times within
    /// <paramref name="window"/>. When several qualify, the one with the most failures is reported.
    /// </summary>
    public static RestartLoopInfo? Detect(IEnumerable<(string Container, DateTime Time)> failures, DateTime now, TimeSpan window, int threshold = 3)
    {
        var since = now - window;
        return failures
            .Where(f => f.Time >= since)
            .GroupBy(f => f.Container)
            .Where(g => g.Count() >= threshold)
            .OrderByDescending(g => g.Count())
            .Select(g => new RestartLoopInfo(g.Key, g.Count(),
                Math.Max(1, (int)Math.Ceiling((g.Max(f => f.Time) - g.Min(f => f.Time)).TotalMinutes))))
            .FirstOrDefault();
    }
}
