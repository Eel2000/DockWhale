using System.Globalization;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

/// <summary>One continuous run of a container: from a start event to the die event that ended it.</summary>
public sealed record ContainerRun(DateTime StartUtc, TimeSpan Duration, int ExitCode, bool StillRunning)
{
    public string DurationText => WindowsBuild.FormatUptime(StartUtc, StartUtc + Duration);

    /// <summary>"9 s, exit 1" or "running" for the run that is still going.</summary>
    public string Label => StillRunning ? Strings.Runs_Running.Fmt(DurationText) : Strings.Runs_Ended.Fmt(DurationText, ExitCode);

    public string StartText => StartUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
    public bool Failed => !StillRunning && ExitCode != 0;
}

/// <summary>A row of the per-container event table: what happened and a plain-words detail.</summary>
public sealed record ContainerEventRow(HostEvent Event, string Detail);

public sealed record ExitExplanation(int ExitCode, DateTime AtUtc, int Failures, int Minutes, string? LastError)
{
    public string AtText => AtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    public string Summary => Failures > 1
        ? Strings.Why_ExitRestarts.Fmt(ExitCode, AtText, Failures - 1, Minutes)
        : Strings.Why_Exit.Fmt(ExitCode, AtText);
}

public static class ContainerRuns
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private static IEnumerable<HostEvent> Ordered(IEnumerable<HostEvent> events) => events.OrderBy(e => e.Time);

    /// <summary>Pairs each start with the die that ended it. A start with no die yet is the run still going.</summary>
    public static IReadOnlyList<ContainerRun> From(IEnumerable<HostEvent> containerEvents, DateTime nowUtc)
    {
        var runs = new List<ContainerRun>();
        DateTime? start = null;

        foreach (var e in Ordered(containerEvents))
        {
            if (e.Action == "start")
            {
                start = e.Time;
            }
            else if (e.Action == "die" && start is { } s)
            {
                runs.Add(new ContainerRun(s, e.Time - s, e.ExitCode, false));
                start = null;
            }
        }

        if (start is { } running)
            runs.Add(new ContainerRun(running, nowUtc - running, 0, true));
        return runs;
    }

    /// <summary>
    /// "Restart loop. 5 exits with code 1 in 12 minutes, each after under 20 seconds": the recent failed runs, or null
    /// when there are fewer than three.
    /// </summary>
    public static (int Count, int ExitCode, int Minutes, int MaxSeconds)? Loop(IReadOnlyList<ContainerRun> runs, DateTime nowUtc)
    {
        var recent = runs.Where(r => r.Failed && r.StartUtc + r.Duration >= nowUtc - Window).ToList();
        if (recent.Count < 3) return null;

        var minutes = Math.Max(1, (int)Math.Ceiling((recent.Max(r => r.StartUtc + r.Duration) - recent.Min(r => r.StartUtc)).TotalMinutes));
        var code = recent.GroupBy(r => r.ExitCode).OrderByDescending(g => g.Count()).First().Key;
        var maxSeconds = (int)Math.Ceiling(recent.Max(r => r.Duration.TotalSeconds));
        return (recent.Count, code, minutes, maxSeconds);
    }

    /// <summary>Newest first, each with a plain-words detail ("exit code 1, ran 9 seconds", "restart 4").</summary>
    public static IReadOnlyList<ContainerEventRow> Describe(IEnumerable<HostEvent> containerEvents)
    {
        var rows = new List<ContainerEventRow>();
        DateTime? lastStart = null;
        var seenDie = false; // a start after an earlier exit is a restart; the very first start is just a start
        var restarts = 0;

        foreach (var e in Ordered(containerEvents))
        {
            string detail;
            switch (e.Action)
            {
                case "start":
                    if (seenDie) restarts++;
                    detail = seenDie ? Strings.Runs_DetailRestart.Fmt(restarts) : Strings.Runs_DetailStart;
                    lastStart = e.Time;
                    break;
                case "die":
                    seenDie = true;
                    detail = lastStart is { } s
                        ? Strings.Runs_DetailDied.Fmt(e.ExitCode, WindowsBuild.FormatUptime(s, e.Time))
                        : Strings.Runs_DetailExit.Fmt(e.ExitCode);
                    lastStart = null;
                    break;
                case "create":
                    detail = Strings.Runs_DetailCreate;
                    break;
                default:
                    detail = e.Subject;
                    break;
            }
            rows.Add(new ContainerEventRow(e, detail));
        }

        rows.Reverse();
        return rows;
    }

    /// <summary>
    /// Answers "Why did this exit?": the latest failed exit, how many failures came in the last 15 minutes, and the last
    /// error the container logged before it died.
    /// </summary>
    public static ExitExplanation? Explain(IEnumerable<HostEvent> containerEvents, IEnumerable<LogLine> logs, DateTime nowUtc)
    {
        var failures = containerEvents.Where(e => e.Action == "die" && e.ExitCode != 0).OrderBy(e => e.Time).ToList();
        if (failures.Count == 0) return null;

        var last = failures[^1];
        var inWindow = failures.Where(e => e.Time >= last.Time - Window).ToList();
        var minutes = Math.Max(1, (int)Math.Ceiling((last.Time - inWindow[0].Time).TotalMinutes));

        var errors = logs.Where(l => l.IsError).OrderBy(l => l.Time).ToList();
        var lastError = errors.LastOrDefault(l => l.Time <= last.Time.AddSeconds(2)) ?? errors.LastOrDefault();

        return new ExitExplanation(last.ExitCode, last.Time, inWindow.Count, minutes, lastError?.Message);
    }
}
