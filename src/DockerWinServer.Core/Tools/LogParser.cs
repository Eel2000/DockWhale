using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static partial class LogParser
{
    public const int SeriesCount = 5;

    // docker logs --timestamps: "2026-11-30T14:03:44.123456789Z message" (nine fractional digits, which .NET cannot parse)
    [GeneratedRegex(@"^(?<date>\d{4}-\d{2}-\d{2})T(?<time>\d{2}:\d{2}:\d{2})(?:\.(?<frac>\d+))?(?<zone>Z|[+-]\d{2}:\d{2})\s?(?<msg>.*)$", RegexOptions.Singleline)]
    private static partial Regex TimestampPrefix();

    [GeneratedRegex(@"(?i)^\W*(fail|crit|fatal|error|err)\b|\[(?i:error|err|fatal|critical)\]|\b(ERROR|FATAL|CRITICAL)\b")]
    private static partial Regex ExplicitError();

    [GeneratedRegex(@"(?i)^\W*warn(ing)?\b|\[(?i:warn|warning)\]|\bWARN(ING)?\b")]
    private static partial Regex ExplicitWarn();

    [GeneratedRegex(@"(?i)^\W*(info|dbug|debug|trce|trace)\b|\[(?i:info|debug|trace)\]|\b(INFO|DEBUG|TRACE)\b")]
    private static partial Regex ExplicitInfo();

    // "Exception" also ends .NET exception type names (SqlException, TimeoutException), so no leading word boundary.
    [GeneratedRegex(@"(?i)exception\b|\bpanic\b")]
    private static partial Regex ImpliedError();

    [GeneratedRegex(@"(?i)\bfail(ed|ure)\b|\btimed? ?out\b|\bretry(ing)?\b")]
    private static partial Regex ImpliedWarn();

    /// <summary>Splits the timestamp off a raw log line and works out its severity.</summary>
    /// <param name="fallbackTime">Used when the line carries no timestamp.</param>
    public static LogLine Parse(string raw, string container, DateTime? fallbackTime = null)
    {
        var text = raw.TrimEnd('\r', '\n');
        var time = fallbackTime ?? DateTime.UtcNow;

        if (TimestampPrefix().Match(text) is { Success: true } m)
        {
            var frac = m.Groups["frac"].Success ? "." + m.Groups["frac"].Value[..Math.Min(7, m.Groups["frac"].Value.Length)] : "";
            var iso = $"{m.Groups["date"].Value}T{m.Groups["time"].Value}{frac}{m.Groups["zone"].Value}";
            if (DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                time = parsed.UtcDateTime;
            text = m.Groups["msg"].Value;
        }

        return new LogLine(time, container, DetectSeverity(text), text, SeriesFor(container));
    }

    /// <summary>Explicit level markers win; otherwise a few telling words decide; the default is Info.</summary>
    public static LogSeverity DetectSeverity(string message)
    {
        if (ExplicitError().IsMatch(message)) return LogSeverity.Error;
        if (ExplicitWarn().IsMatch(message)) return LogSeverity.Warn;
        if (ExplicitInfo().IsMatch(message)) return LogSeverity.Info;
        if (ImpliedError().IsMatch(message)) return LogSeverity.Error;
        if (ImpliedWarn().IsMatch(message)) return LogSeverity.Warn;
        return LogSeverity.Info;
    }

    /// <summary>Stable colour slot per container name. (string.GetHashCode changes between runs, so it is not used.)</summary>
    public static int SeriesFor(string container)
    {
        var hash = 17;
        foreach (var c in container) hash = unchecked(hash * 31 + c);
        return (hash & int.MaxValue) % SeriesCount;
    }
}
