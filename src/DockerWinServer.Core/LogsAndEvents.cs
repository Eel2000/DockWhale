using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

public enum LogSeverity { Info, Warn, Error }

/// <summary>One line of a container's log, with the container it came from.</summary>
public sealed record LogLine(DateTime Time, string Container, LogSeverity Severity, string Message, int Series)
{
    /// <summary>Local time of day, as in the mockup (14:03:44).</summary>
    public string TimeText => Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    // Log level names are what the application itself writes: shown as-is, not translated.
    public string SeverityText => Severity switch { LogSeverity.Error => "ERROR", LogSeverity.Warn => "WARN", _ => "INFO" };

    public bool IsError => Severity == LogSeverity.Error;
    public bool IsWarn => Severity == LogSeverity.Warn;
    public bool IsInfo => Severity == LogSeverity.Info;

    // Each container keeps one of five colours; the view maps these to theme-aware brushes.
    public bool IsSeries0 => Series == 0;
    public bool IsSeries1 => Series == 1;
    public bool IsSeries2 => Series == 2;
    public bool IsSeries3 => Series == 3;
    public bool IsSeries4 => Series == 4;
}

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

public sealed record LogFilterOptions(string Search, bool ErrorsOnly, DateTime? SinceUtc, IReadOnlySet<string>? Containers);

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

public enum LogLevelFilter { All, Warnings, Errors }

/// <summary>The search and level filter on one container's log, including the optional regular-expression search.</summary>
public static class ContainerLogFilter
{
    /// <summary>
    /// "Warnings" means warnings and errors; "Errors" means errors only. A regex that does not compile is reported
    /// through <c>PatternValid</c> and the text filter is skipped, so a half-typed pattern never empties the log.
    /// </summary>
    public static (Func<LogLine, bool> Predicate, bool PatternValid) Create(string search, bool useRegex, LogLevelFilter level)
    {
        Func<string, bool>? text = null;
        var valid = true;

        if (search.Length > 0)
        {
            if (useRegex)
            {
                try
                {
                    // A timeout keeps a pathological pattern from freezing the window while the log scrolls.
                    var regex = new Regex(search, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                    text = s =>
                    {
                        try { return regex.IsMatch(s); }
                        catch (RegexMatchTimeoutException) { return false; }
                    };
                }
                catch (ArgumentException)
                {
                    valid = false;
                }
            }
            else
            {
                text = s => s.Contains(search, StringComparison.OrdinalIgnoreCase);
            }
        }

        bool LevelOk(LogLine l) => level switch
        {
            LogLevelFilter.Errors => l.IsError,
            LogLevelFilter.Warnings => !l.IsInfo,
            _ => true,
        };

        return (l => LevelOk(l) && (text is null || text(l.Message)), valid);
    }
}

public enum HostEventKind { Neutral, Good, Bad, Info }

/// <summary>One entry of the "Host event timeline".</summary>
/// <param name="Action">Docker's own action name ("die", "start"...), kept so code can reason about events whose Verb is translated text.</param>
public sealed record HostEvent(DateTime Time, string Verb, string Subject, HostEventKind Kind, string Container = "", int ExitCode = 0, string Action = "")
{
    public bool IsGood => Kind == HostEventKind.Good;
    public bool IsBad => Kind == HostEventKind.Bad;
    public bool IsInfo => Kind == HostEventKind.Info;

    /// <summary>"14:03:53" for today, "Yesterday", or the date for anything older.</summary>
    public string TimeText => TimeLabel(Time, DateTime.Now);

    public static string TimeLabel(DateTime time, DateTime now)
    {
        var local = time.ToLocalTime();
        var today = now.Date;
        return local.Date == today ? local.ToString("HH:mm:ss", CultureInfo.CurrentCulture)
            : local.Date == today.AddDays(-1) ? Strings.Time_Yesterday
            : local.ToString("d MMM", CultureInfo.CurrentCulture);
    }
}

public static class HostEvents
{
    /// <summary>
    /// Maps one Docker event to a timeline entry, or null for events that would only add noise (exec, attach, health probes...).
    /// </summary>
    public static HostEvent? From(string? type, string? action, string name, string? exitCode, DateTime time)
    {
        HostEvent E(string verb, string subject, HostEventKind kind, string container = "", int code = 0)
            => new(time, verb, subject, kind, container, code, action ?? "");

        int.TryParse(exitCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code);

        return (type, action) switch
        {
            ("container", "die") when code != 0 => E(Strings.Event_Die, Strings.Event_Subject_Exit.Fmt(name, code), HostEventKind.Bad, name, code),
            ("container", "die") => E(Strings.Event_Die, name, HostEventKind.Neutral, name),
            ("container", "oom") => E(Strings.Event_Oom, name, HostEventKind.Bad, name),
            ("container", "start") => E(Strings.Event_Start, name, HostEventKind.Good, name),
            ("container", "restart") => E(Strings.Event_Restart, name, HostEventKind.Good, name),
            ("container", "stop") => E(Strings.Event_Stop, name, HostEventKind.Neutral, name),
            ("container", "create") => E(Strings.Event_Create, name, HostEventKind.Info, name),
            ("container", "destroy") => E(Strings.Event_Destroy, name, HostEventKind.Neutral, name),
            ("image", "pull") => E(Strings.Event_Pull, name, HostEventKind.Info),
            ("image", "delete") => E(Strings.Event_Delete, name, HostEventKind.Neutral),
            ("network", "create") => E(Strings.Event_Create, Strings.Event_Subject_Network.Fmt(name), HostEventKind.Info),
            ("network", "destroy") => E(Strings.Event_Destroy, Strings.Event_Subject_Network.Fmt(name), HostEventKind.Neutral),
            ("volume", "create") => E(Strings.Event_Create, Strings.Event_Subject_Volume.Fmt(name), HostEventKind.Info),
            ("volume", "destroy") => E(Strings.Event_Destroy, Strings.Event_Subject_Volume.Fmt(name), HostEventKind.Neutral),
            _ => null,
        };
    }
}

public sealed record RestartLoopInfo(string Container, int Count, int Minutes);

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
