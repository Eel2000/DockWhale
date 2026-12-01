using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static class LogFilter
{
    public static bool Matches(LogLine line, LogFilterOptions o)
    {
        if (o.ErrorsOnly && !line.IsError) return false;
        if (o.SinceUtc is { } since && line.Time < since) return false;
        if (o.Containers is { } set && !set.Contains(line.Container)) return false;
        if (o.Search.Length > 0
            && !line.Message.Contains(o.Search, StringComparison.OrdinalIgnoreCase)
            && !line.Container.Contains(o.Search, StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }
}
