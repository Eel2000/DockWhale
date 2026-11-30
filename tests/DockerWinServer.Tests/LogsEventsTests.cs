using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class LogsEventsTests
{
    // ---- parsing ---------------------------------------------------------------------------------------------

    [Fact]
    public void Parse_splits_off_a_docker_timestamp_with_nine_fractional_digits()
    {
        var line = LogParser.Parse("2026-11-30T14:03:44.123456789Z Starting Shop.Api 3.4.1", "shop-api");

        Assert.Equal("Starting Shop.Api 3.4.1", line.Message);
        Assert.Equal("shop-api", line.Container);
        Assert.Equal(new DateTime(2026, 11, 30, 14, 3, 44, DateTimeKind.Utc).AddTicks(1234567), line.Time);
        Assert.Equal(DateTimeKind.Utc, line.Time.Kind);
    }

    [Fact]
    public void Parse_accepts_a_timestamp_without_fractional_seconds()
        => Assert.Equal("hello", LogParser.Parse("2026-11-30T14:03:44Z hello", "c").Message);

    [Fact]
    public void Parse_uses_the_fallback_time_when_the_line_has_no_timestamp()
    {
        var fallback = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var line = LogParser.Parse("plain output line\r\n", "c", fallback);

        Assert.Equal("plain output line", line.Message); // trailing newline removed
        Assert.Equal(fallback, line.Time);
    }

    [Theory]
    [InlineData("Starting Shop.Api 3.4.1 on Windows Server Core", LogSeverity.Info)]
    [InlineData("GET /cart 200 in 42 ms", LogSeverity.Info)]
    [InlineData("INFO Process exited with code 1", LogSeverity.Info)]
    [InlineData("WARN Connection attempt 1 failed, retrying in 2s", LogSeverity.Warn)]
    [InlineData("Connection attempt 1 failed, retrying in 2s", LogSeverity.Warn)]        // implied by wording
    [InlineData("Upstream shop-api returned 502 for /api/orders", LogSeverity.Info)]     // no marker: stays Info
    [InlineData("ERROR SqlException: Login failed for user CONTOSO\\shop-svc$", LogSeverity.Error)]
    [InlineData("SqlException: Login failed for user CONTOSO\\shop-svc$", LogSeverity.Error)] // implied by "Exception"
    [InlineData("fail: Microsoft.AspNetCore.Server.Kestrel[13]", LogSeverity.Error)]       // .NET console logger
    [InlineData("warn: Microsoft.AspNetCore.HttpsPolicy[3]", LogSeverity.Warn)]
    [InlineData("info: Microsoft.Hosting.Lifetime[0]", LogSeverity.Info)]
    [InlineData("[error] disk full", LogSeverity.Error)]
    [InlineData("level=fatal msg=\"out of memory\" FATAL", LogSeverity.Error)]
    public void DetectSeverity_reads_explicit_markers_first_then_telling_words(string message, LogSeverity expected)
        => Assert.Equal(expected, LogParser.DetectSeverity(message));

    [Fact]
    public void An_explicit_info_marker_beats_a_scary_word()
        => Assert.Equal(LogSeverity.Info, LogParser.DetectSeverity("INFO recovered from exception state"));

    [Fact]
    public void SeriesFor_is_stable_and_within_range()
    {
        foreach (var name in new[] { "shop-api", "shop-web", "shop-worker", "shop-db", "iis-legacy", "" })
        {
            var s = LogParser.SeriesFor(name);
            Assert.InRange(s, 0, LogParser.SeriesCount - 1);
            Assert.Equal(s, LogParser.SeriesFor(name));
        }
    }

    [Fact]
    public void Log_line_exposes_display_text_and_flags()
    {
        var line = new LogLine(new DateTime(2026, 11, 30, 14, 3, 53, DateTimeKind.Utc), "shop-api", LogSeverity.Error, "boom", 2);

        Assert.Equal("ERROR", line.SeverityText);
        Assert.True(line.IsError);
        Assert.False(line.IsWarn);
        Assert.True(line.IsSeries2);
        Assert.False(line.IsSeries0);
    }

    // ---- filtering -------------------------------------------------------------------------------------------

    private static LogLine L(string container, LogSeverity severity, string message, DateTime? time = null) =>
        new(time ?? DateTime.UtcNow, container, severity, message, 0);

    private static LogFilterOptions Opts(string search = "", bool errors = false, DateTime? since = null, params string[] containers) =>
        new(search, errors, since, containers.Length == 0 ? null : containers.ToHashSet());

    [Fact]
    public void Filter_passes_everything_when_nothing_is_set()
        => Assert.True(LogFilter.Matches(L("a", LogSeverity.Info, "x"), Opts()));

    [Fact]
    public void Errors_only_drops_info_and_warnings()
    {
        Assert.False(LogFilter.Matches(L("a", LogSeverity.Warn, "x"), Opts(errors: true)));
        Assert.True(LogFilter.Matches(L("a", LogSeverity.Error, "x"), Opts(errors: true)));
    }

    [Fact]
    public void Search_matches_the_message_or_the_container_ignoring_case()
    {
        Assert.True(LogFilter.Matches(L("shop-api", LogSeverity.Info, "Connection refused"), Opts("REFUSED")));
        Assert.True(LogFilter.Matches(L("shop-api", LogSeverity.Info, "ok"), Opts("shop-API")));
        Assert.False(LogFilter.Matches(L("shop-api", LogSeverity.Info, "ok"), Opts("nope")));
    }

    [Fact]
    public void Time_window_drops_older_lines()
    {
        var now = DateTime.UtcNow;
        var window = Opts(since: now.AddMinutes(-15));

        Assert.True(LogFilter.Matches(L("a", LogSeverity.Info, "x", now.AddMinutes(-5)), window));
        Assert.False(LogFilter.Matches(L("a", LogSeverity.Info, "x", now.AddMinutes(-20)), window));
    }

    [Fact]
    public void Container_scope_keeps_only_those_containers()
    {
        var scope = Opts(containers: ["shop-api", "shop-web"]);

        Assert.True(LogFilter.Matches(L("shop-api", LogSeverity.Info, "x"), scope));
        Assert.False(LogFilter.Matches(L("log-monitor", LogSeverity.Info, "x"), scope));
    }

    // ---- host events -----------------------------------------------------------------------------------------

    private static readonly DateTime T = new(2026, 11, 30, 14, 3, 53, DateTimeKind.Utc);

    [Fact]
    public void A_container_dying_with_a_non_zero_code_is_a_bad_event_that_names_the_code()
    {
        var e = HostEvents.From("container", "die", "shop-api", "1", T);

        Assert.NotNull(e);
        Assert.Equal("die", e.Verb);
        Assert.Equal("shop-api exit code 1", e.Subject);
        Assert.True(e.IsBad);
        Assert.Equal(1, e.ExitCode);
        Assert.Equal("shop-api", e.Container);
    }

    [Fact]
    public void A_clean_exit_is_not_a_bad_event()
        => Assert.False(HostEvents.From("container", "die", "build-agent", "0", T)!.IsBad);

    [Theory]
    [InlineData("container", "start", "start", true, false)]
    [InlineData("container", "oom", "out of memory", false, true)]
    [InlineData("image", "pull", "pull", false, false)]
    public void Events_map_to_a_verb_and_colour(string type, string action, string verb, bool good, bool bad)
    {
        var e = HostEvents.From(type, action, "x", null, T);

        Assert.Equal(verb, e!.Verb);
        Assert.Equal(good, e.IsGood);
        Assert.Equal(bad, e.IsBad);
    }

    [Fact]
    public void Network_and_volume_events_say_what_they_are()
    {
        Assert.Equal("network shop-net", HostEvents.From("network", "create", "shop-net", null, T)!.Subject);
        Assert.Equal("volume data", HostEvents.From("volume", "create", "data", null, T)!.Subject);
    }

    [Theory]
    [InlineData("container", "exec_start: cmd")]
    [InlineData("container", "attach")]
    [InlineData("container", "health_status: healthy")]
    [InlineData("daemon", "reload")]
    [InlineData(null, null)]
    public void Noisy_or_unknown_events_are_dropped(string? type, string? action)
        => Assert.Null(HostEvents.From(type, action, "x", null, T));

    [Fact]
    public void Time_label_is_a_clock_today_then_yesterday_then_a_date()
    {
        var now = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Local);

        Assert.Equal("14:03:53", HostEvent.TimeLabel(new DateTime(2026, 11, 30, 14, 3, 53, DateTimeKind.Local), now));
        Assert.Equal("Yesterday", HostEvent.TimeLabel(new DateTime(2026, 11, 29, 20, 0, 0, DateTimeKind.Local), now));
        Assert.Equal("25 Nov", HostEvent.TimeLabel(new DateTime(2026, 11, 25, 8, 0, 0, DateTimeKind.Local), now));
    }

    // ---- restart loops ---------------------------------------------------------------------------------------

    [Fact]
    public void Three_failures_within_the_window_make_a_restart_loop()
    {
        var now = new DateTime(2026, 11, 30, 14, 30, 0, DateTimeKind.Utc);
        var failures = new[]
        {
            ("shop-api", now.AddMinutes(-12)), ("shop-api", now.AddMinutes(-8)), ("shop-api", now.AddMinutes(-1)),
            ("log-monitor", now.AddMinutes(-3)),
        };

        var loop = RestartLoop.Detect(failures, now, TimeSpan.FromMinutes(15));

        Assert.NotNull(loop);
        Assert.Equal("shop-api", loop.Container);
        Assert.Equal(3, loop.Count);
        Assert.Equal(11, loop.Minutes);
    }

    [Fact]
    public void Failures_outside_the_window_or_below_the_threshold_are_not_a_loop()
    {
        var now = new DateTime(2026, 11, 30, 14, 30, 0, DateTimeKind.Utc);

        Assert.Null(RestartLoop.Detect([("a", now.AddMinutes(-1)), ("a", now.AddMinutes(-2))], now, TimeSpan.FromMinutes(15)));
        Assert.Null(RestartLoop.Detect([("a", now.AddHours(-3)), ("a", now.AddHours(-3)), ("a", now.AddHours(-3))], now, TimeSpan.FromMinutes(15)));
    }

    [Fact]
    public void The_busiest_failing_container_is_the_one_reported()
    {
        var now = new DateTime(2026, 11, 30, 14, 30, 0, DateTimeKind.Utc);
        var failures = new List<(string, DateTime)>();
        for (var i = 0; i < 3; i++) failures.Add(("a", now.AddMinutes(-i)));
        for (var i = 0; i < 5; i++) failures.Add(("b", now.AddMinutes(-i)));

        Assert.Equal("b", RestartLoop.Detect(failures, now, TimeSpan.FromMinutes(15))!.Container);
    }
}
