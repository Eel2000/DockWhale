using System.Text.Json.Nodes;
using Docker.DotNet.Models;
using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class ContainerTabsTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 14, 0, 0, DateTimeKind.Utc);

    private static HostEvent Ev(string action, double minutes, int exit = 0, string container = "shop-api") =>
        HostEvents.From("container", action, container, exit.ToString(), T0.AddMinutes(minutes))!;

    // ---- runs ------------------------------------------------------------------------------------------------

    [Fact]
    public void Runs_pair_each_start_with_the_exit_that_ended_it()
    {
        var events = new[] { Ev("start", 0), Ev("die", 0.5, 1), Ev("start", 1), Ev("die", 1.1, 1) };

        var runs = ContainerRuns.From(events, T0.AddMinutes(5));

        Assert.Equal(2, runs.Count);
        Assert.Equal(TimeSpan.FromSeconds(30), runs[0].Duration);
        Assert.Equal(1, runs[0].ExitCode);
        Assert.All(runs, r => Assert.False(r.StillRunning));
        Assert.True(runs[0].Failed);
    }

    [Fact]
    public void A_start_with_no_exit_yet_is_the_run_still_going()
    {
        var runs = ContainerRuns.From([Ev("start", 0)], T0.AddMinutes(90));

        var run = Assert.Single(runs);
        Assert.True(run.StillRunning);
        Assert.Equal(TimeSpan.FromMinutes(90), run.Duration);
        Assert.False(run.Failed);
    }

    [Fact]
    public void Runs_do_not_depend_on_the_order_events_arrive_in()
    {
        var shuffled = new[] { Ev("die", 0.5, 1), Ev("start", 0) };
        Assert.Single(ContainerRuns.From(shuffled, T0.AddMinutes(5)));
    }

    [Fact]
    public void An_exit_with_no_matching_start_is_ignored()
        => Assert.Empty(ContainerRuns.From([Ev("die", 1, 1)], T0.AddMinutes(5)));

    [Fact]
    public void Three_quick_failures_make_a_restart_loop()
    {
        var events = new List<HostEvent>();
        for (var i = 0; i < 5; i++) { events.Add(Ev("start", i * 2.0)); events.Add(Ev("die", i * 2.0 + 0.25, 1)); }
        var runs = ContainerRuns.From(events, T0.AddMinutes(9.5));

        var loop = ContainerRuns.Loop(runs, T0.AddMinutes(9.5));

        Assert.NotNull(loop);
        Assert.Equal(5, loop.Value.Count);
        Assert.Equal(1, loop.Value.ExitCode);
        Assert.Equal(15, loop.Value.MaxSeconds);
        Assert.True(loop.Value.Minutes >= 8);
    }

    [Fact]
    public void Fewer_than_three_failures_or_old_ones_are_not_a_loop()
    {
        var two = ContainerRuns.From([Ev("start", 0), Ev("die", 0.1, 1), Ev("start", 1), Ev("die", 1.1, 1)], T0.AddMinutes(2));
        Assert.Null(ContainerRuns.Loop(two, T0.AddMinutes(2)));

        var old = ContainerRuns.From([Ev("start", 0), Ev("die", 0.1, 1), Ev("start", 1), Ev("die", 1.1, 1), Ev("start", 2), Ev("die", 2.1, 1)], T0);
        Assert.Null(ContainerRuns.Loop(old, T0.AddHours(3)));
    }

    [Fact]
    public void The_event_table_describes_each_event_newest_first_and_counts_restarts()
    {
        var events = new[] { Ev("create", -1), Ev("start", 0), Ev("die", 0.15, 1), Ev("start", 1), Ev("die", 1.1, 1) };

        var rows = ContainerRuns.Describe(events);

        Assert.Equal(5, rows.Count);
        Assert.Equal("exit code 1, ran 6 s", rows[0].Detail);   // newest first
        Assert.Equal("restart 1", rows[1].Detail);
        Assert.Equal("exit code 1, ran 9 s", rows[2].Detail);
        Assert.Equal("started", rows[3].Detail);
        Assert.Equal("created", rows[4].Detail);
    }

    // ---- why did this exit -----------------------------------------------------------------------------------

    [Fact]
    public void Explain_reports_the_latest_failure_the_restarts_and_the_last_error_before_it()
    {
        var events = new[] { Ev("die", 0, 1), Ev("die", 4, 1), Ev("die", 8, 1), Ev("start", 9) };
        var logs = new[]
        {
            new LogLine(T0.AddMinutes(7.99), "shop-api", LogSeverity.Error, "SqlException: Login failed", 0),
            new LogLine(T0.AddMinutes(8.5), "shop-api", LogSeverity.Info, "starting again", 0),
        };

        var why = ContainerRuns.Explain(events, logs, T0.AddMinutes(10));

        Assert.NotNull(why);
        Assert.Equal(1, why.ExitCode);
        Assert.Equal(3, why.Failures);
        Assert.Equal(8, why.Minutes);
        Assert.Equal("SqlException: Login failed", why.LastError);
        Assert.Contains("restarted 2 times in 8 minutes", why.Summary);
    }

    [Fact]
    public void Explain_is_null_when_the_container_never_failed()
        => Assert.Null(ContainerRuns.Explain([Ev("die", 0, 0)], [], T0));

    [Fact]
    public void A_single_failure_has_no_restart_clause()
        => Assert.DoesNotContain("restarted", ContainerRuns.Explain([Ev("die", 0, 137)], [], T0)!.Summary);

    // ---- inspect ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ConnectionStrings__Shop", true)]
    [InlineData("Jwt__Secret", true)]
    [InlineData("DB_PASSWORD", true)]
    [InlineData("API_KEY", true)]
    [InlineData("AccessToken", true)]
    [InlineData("ASPNETCORE_URLS", false)]
    [InlineData("Logging__Level", false)]
    [InlineData("PATH", false)]
    [InlineData("MONKEY", false)]
    public void Secret_looking_variable_names_are_recognised(string name, bool secret)
        => Assert.Equal(secret, ContainerInspector.IsSecretName(name));

    [Fact]
    public void ParseEnv_splits_on_the_first_equals_only()
    {
        var v = ContainerInspector.ParseEnv("ConnectionStrings__Shop=Server=db;Password=x");

        Assert.Equal("ConnectionStrings__Shop", v.Name);
        Assert.Equal("Server=db;Password=x", v.Value);
        Assert.True(v.IsSecret);
    }

    [Theory]
    [InlineData("always", 0, "Always")]
    [InlineData("unless-stopped", 0, "Unless stopped")]
    [InlineData("on-failure", 0, "On failure")]
    [InlineData("on-failure", 3, "On failure, up to 3 times")]
    [InlineData("no", 0, "No")]
    [InlineData("", 0, "No")]
    [InlineData(null, 0, "No")]
    public void Restart_policy_is_shown_in_plain_words(string? kind, long retries, string expected)
        => Assert.Equal(expected, ContainerInspector.RestartPolicyText(kind, retries));

    [Fact]
    public void A_credential_spec_is_read_from_the_security_options()
    {
        Assert.Equal("file://shop-svc.json", ContainerInspector.CredentialSpecFrom(["seccomp=x", "credentialspec=file://shop-svc.json"]));
        Assert.Equal("", ContainerInspector.CredentialSpecFrom(["seccomp=x"]));
        Assert.Equal("", ContainerInspector.CredentialSpecFrom(null));
    }

    private static ContainerInspectResponse Inspect() => new()
    {
        ID = "9f2c41ab7e10",
        Name = "/shop-api",
        RestartCount = 5,
        Created = new DateTime(2026, 11, 29, 13, 41, 0, DateTimeKind.Utc),
        Config = new ContainerConfig
        {
            Image = "dotnet/aspnet:8.0-nanoserver-ltsc2022",
            WorkingDir = @"C:\app",
            Env = ["ASPNETCORE_URLS=http://+:8080", "Jwt__Secret=hunter2", "ConnectionStrings__Shop=Server=db;Password=pw"],
        },
        HostConfig = new HostConfig { Isolation = "process", SecurityOpt = ["credentialspec=file://x.json"] },
        Mounts = [new MountPoint { Type = "bind", Source = @"D:\docker\uploads", Destination = @"C:\app\uploads", RW = true }],
    };

    [Fact]
    public void Inspect_is_flattened_into_what_the_tab_shows()
    {
        var info = ContainerInspector.From(Inspect());

        Assert.Equal("shop-api", info.Name);                 // leading slash removed
        Assert.Equal("dotnet/aspnet:8.0-nanoserver-ltsc2022", info.Image);
        Assert.Equal(@"C:\app", info.WorkingDir);
        Assert.Equal(5, info.RestartCount);
        Assert.True(info.HasCredentialSpec);
        Assert.Equal("Process", info.IsolationText);
        var mount = Assert.Single(info.Mounts);
        Assert.True(mount.IsBind);
        Assert.Equal("read and write", mount.AccessText);
        Assert.Equal(3, info.Env.Count);
        Assert.Equal(2, info.Env.Count(e => e.IsSecret));
    }

    [Fact]
    public void Raw_json_uses_dockers_field_names_and_masks_secret_values()
    {
        var json = ContainerInspector.ToRawJson(Inspect());

        Assert.DoesNotContain("hunter2", json);
        Assert.DoesNotContain("Password=pw", json);
        Assert.Contains("Jwt__Secret=" + ContainerInspector.MaskedValue, json);
        Assert.Contains("ASPNETCORE_URLS=http://+:8080", json);   // ordinary values stay readable

        var node = JsonNode.Parse(json)!;
        Assert.Equal("9f2c41ab7e10", node["Id"]!.GetValue<string>());
        Assert.Equal(5, node["RestartCount"]!.GetValue<int>());
        Assert.Null(node["State"]);   // unset (null) fields are left out, so the JSON stays readable
    }

    [Fact]
    public void Friendly_time_says_today_yesterday_or_the_date()
    {
        var now = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Local);

        Assert.Equal("13:41", FriendlyTime.Describe(new DateTime(2026, 11, 30, 13, 41, 0, DateTimeKind.Local), now));
        Assert.Equal("Yesterday 13:41", FriendlyTime.Describe(new DateTime(2026, 11, 29, 13, 41, 0, DateTimeKind.Local), now));
        Assert.Equal("24 Nov 13:41", FriendlyTime.Describe(new DateTime(2026, 11, 24, 13, 41, 0, DateTimeKind.Local), now));
    }

    // ---- files -----------------------------------------------------------------------------------------------

    private const string DirOutput = """
         Volume in drive C has no label.
         Volume Serial Number is 1234-ABCD

         Directory of C:\app

        11/30/2026  09:15 AM    <DIR>          .
        11/30/2026  09:15 AM    <DIR>          ..
        11/30/2026  09:15 AM    <DIR>          uploads
        11/29/2026  01:41 PM    <JUNCTION>     logs [\??\C:\data\logs]
        11/28/2026  08:02 AM            462848 Shop.Api.dll
        11/28/2026  08:02 AM            192512 Shop.Data.dll
        11/28/2026  08:02 AM              1230 appsettings.json
        11/28/2026  08:02 AM               640 web.config
                       4 File(s)         657230 bytes
                       4 Dir(s)   12345678900 bytes free
        """;

    [Fact]
    public void A_dir_listing_becomes_folders_first_then_files_without_the_dot_entries_or_summary_lines()
    {
        var entries = DirListing.Parse(DirOutput);

        Assert.Equal(["logs", "uploads", "appsettings.json", "Shop.Api.dll", "Shop.Data.dll", "web.config"], entries.Select(e => e.Name));
        Assert.True(entries[0].IsDirectory);                       // a junction counts as a folder
        Assert.DoesNotContain(entries, e => e.Name.Contains('['));  // its [target] is dropped from the name
        var dll = entries.Single(e => e.Name == "Shop.Api.dll");
        Assert.Equal(462848, dll.SizeBytes);
        Assert.Equal(new DateTime(2026, 11, 28, 8, 2, 0), dll.Modified);
        Assert.Equal("File", dll.TypeText);
        Assert.Equal("Folder", entries[1].TypeText);
        Assert.Equal("", entries[1].SizeText);
    }

    [Fact]
    public void Thousands_separators_in_sizes_are_understood()
        => Assert.Equal(1234567, DirListing.Parse("11/28/2026  08:02 AM         1,234,567 big.bin").Single().SizeBytes);

    [Fact]
    public void Output_that_is_not_a_listing_gives_no_entries()
        => Assert.Empty(DirListing.Parse("File Not Found"));

    [Theory]
    [InlineData(@"C:\app", "uploads", @"C:\app\uploads")]
    [InlineData(@"C:\", "app", @"C:\app")]
    [InlineData("C:", "app", @"C:\app")]
    [InlineData("C:/app/", "x", @"C:\app\x")]
    public void Paths_combine_with_single_backslashes(string dir, string name, string expected)
        => Assert.Equal(expected, ContainerPath.Combine(dir, name));

    [Theory]
    [InlineData(@"C:\app\uploads", @"C:\app")]
    [InlineData(@"C:\app", @"C:\")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData("C:", @"C:\")]
    [InlineData(@"C:\app\", @"C:\")]
    public void Parent_stops_at_the_drive_root(string path, string expected)
        => Assert.Equal(expected, ContainerPath.Parent(path));

    [Theory]
    [InlineData(@"C:\", true)]
    [InlineData("C:", true)]
    [InlineData(@"C:\app", false)]
    public void Drive_roots_are_recognised(string path, bool root)
        => Assert.Equal(root, ContainerPath.IsRoot(path));

    [Fact]
    public void A_file_survives_a_round_trip_through_a_tar_archive()
    {
        var content = System.Text.Encoding.UTF8.GetBytes("{ \"Logging\": \"Information\" }");

        using var tar = TarFiles.CreateSingleFile("appsettings.json", content);
        var read = TarFiles.ReadFirstFile(tar, 1024);

        Assert.NotNull(read);
        Assert.Equal("appsettings.json", read.Name);
        Assert.Equal(content, read.Content);
        Assert.False(read.TooLarge);
    }

    [Fact]
    public void A_file_over_the_limit_is_flagged_not_loaded()
    {
        using var tar = TarFiles.CreateSingleFile("big.bin", new byte[5000]);
        var read = TarFiles.ReadFirstFile(tar, 1000);

        Assert.True(read!.TooLarge);
        Assert.Null(read.Content);
    }

    [Fact]
    public void An_archive_without_a_regular_file_reads_as_nothing()
    {
        using var empty = new MemoryStream();
        using (var writer = new System.Formats.Tar.TarWriter(empty, leaveOpen: true))
            writer.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.Directory, "folder/"));
        empty.Position = 0;

        Assert.Null(TarFiles.ReadFirstFile(empty, 1000));
    }

    [Fact]
    public void Only_valid_text_is_offered_to_the_editor()
    {
        Assert.True(TextFiles.TryDecode("héllo { }"u8.ToArray(), out var text));
        Assert.Equal("héllo { }", text);
        Assert.False(TextFiles.TryDecode([0x4D, 0x5A, 0x00, 0x01], out _));       // a binary with NUL bytes
        Assert.False(TextFiles.TryDecode([0xC3, 0x28], out _));                    // invalid UTF-8
    }

    [Fact]
    public void A_file_can_be_streamed_out_of_an_archive_and_one_can_be_built_from_a_stream()
    {
        using var source = new MemoryStream("hello from this PC"u8.ToArray());
        using var tar = TarFiles.CreateFromStream("note.txt", source);
        using var destination = new MemoryStream();

        var name = TarFiles.CopyFirstFileTo(tar, destination);

        Assert.Equal("note.txt", name);
        Assert.Equal("hello from this PC", System.Text.Encoding.UTF8.GetString(destination.ToArray()));
    }

    // ---- container log filter --------------------------------------------------------------------------------

    private static LogLine Ln(LogSeverity s, string msg) => new(T0, "shop-api", s, msg, 0);

    [Fact]
    public void Warnings_include_errors_and_errors_are_only_errors()
    {
        var warn = Ln(LogSeverity.Warn, "w");
        var err = Ln(LogSeverity.Error, "e");
        var info = Ln(LogSeverity.Info, "i");

        var warnings = ContainerLogFilter.Create("", false, LogLevelFilter.Warnings).Predicate;
        var errors = ContainerLogFilter.Create("", false, LogLevelFilter.Errors).Predicate;

        Assert.True(warnings(warn) && warnings(err) && !warnings(info));
        Assert.True(errors(err) && !errors(warn) && !errors(info));
    }

    [Fact]
    public void Plain_search_ignores_case_and_regex_search_uses_the_pattern()
    {
        var line = Ln(LogSeverity.Info, "Connection attempt 2 failed, retrying in 4s");

        Assert.True(ContainerLogFilter.Create("ATTEMPT", false, LogLevelFilter.All).Predicate(line));
        Assert.False(ContainerLogFilter.Create(@"attempt \d+ ok", true, LogLevelFilter.All).Predicate(line));
        Assert.True(ContainerLogFilter.Create(@"attempt \d+ failed|timeout", true, LogLevelFilter.All).Predicate(line));
        Assert.False(ContainerLogFilter.Create("a.c", false, LogLevelFilter.All).Predicate(line)); // not a regex unless asked
    }

    [Fact]
    public void A_pattern_that_does_not_compile_is_reported_and_does_not_hide_the_log()
    {
        var (predicate, valid) = ContainerLogFilter.Create("([unclosed", true, LogLevelFilter.All);

        Assert.False(valid);
        Assert.True(predicate(Ln(LogSeverity.Info, "anything")));
    }

    [Fact]
    public void Level_and_search_combine()
    {
        var (predicate, valid) = ContainerLogFilter.Create("login", false, LogLevelFilter.Errors);

        Assert.True(valid);
        Assert.True(predicate(Ln(LogSeverity.Error, "Login failed")));
        Assert.False(predicate(Ln(LogSeverity.Warn, "Login failed")));
        Assert.False(predicate(Ln(LogSeverity.Error, "disk full")));
    }

    // ---- exec ------------------------------------------------------------------------------------------------

    [Fact]
    public void Commands_are_passed_to_the_shell_as_separate_arguments()
    {
        Assert.Equal(["cmd", "/c", "dir C:\\app"], ShellCommands.Build(ShellKind.Cmd, "dir C:\\app"));
        Assert.Equal(["powershell", "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "Get-Process"],
            ShellCommands.Build(ShellKind.PowerShell, "Get-Process"));
    }

    [Fact]
    public void Quick_commands_cover_both_shells()
    {
        Assert.Contains(ShellCommands.Quick, q => q.Shell == ShellKind.Cmd);
        Assert.Contains(ShellCommands.Quick, q => q.Shell == ShellKind.PowerShell);
        Assert.All(ShellCommands.Quick, q => Assert.False(string.IsNullOrWhiteSpace(q.Command)));
    }

    [Fact]
    public void Exec_output_and_errors_read_as_one_block()
    {
        var result = new ExecResult("out line\r\n", "err line\r\n", 1);

        Assert.False(result.Succeeded);
        Assert.Equal("out line" + Environment.NewLine + "err line", result.Combined);
        Assert.Equal("only out", new ExecResult("only out", "", 0).Combined);
    }

    // ---- stats -----------------------------------------------------------------------------------------------

    [Fact]
    public void Windows_cpu_is_time_used_over_time_available_across_all_processors()
    {
        // 1 second apart (10,000,000 ticks of 100 ns), 2 processors: 20,000,000 available. 8,700,000 used = 43.5 %.
        var read = new DateTime(2026, 11, 30, 14, 0, 1, DateTimeKind.Utc);
        var pct = StatsMath.WindowsCpuPercent(1_000_000, 9_700_000, read.AddSeconds(-1), read, 2);

        Assert.Equal(43.5, pct, 3);
    }

    [Theory]
    [InlineData(0u, 1_000u, 100, 1)]       // no processors reported
    [InlineData(2u, 500u, 1_000, 1)]       // counter went backwards (container restarted)
    [InlineData(2u, 1_000u, 1_000, 0)]     // no time elapsed
    public void Windows_cpu_is_zero_for_unusable_readings(uint procs, ulong current, ulong previous, int seconds)
    {
        var read = new DateTime(2026, 11, 30, 14, 0, 1, DateTimeKind.Utc);
        Assert.Equal(0, StatsMath.WindowsCpuPercent(previous, current, read.AddSeconds(-seconds), read, procs));
    }

    [Fact]
    public void Windows_cpu_never_exceeds_one_hundred_percent()
    {
        var read = new DateTime(2026, 11, 30, 14, 0, 1, DateTimeKind.Utc);
        Assert.Equal(100, StatsMath.WindowsCpuPercent(0, 999_999_999, read.AddSeconds(-1), read, 1));
    }

    [Fact]
    public void Linux_cpu_scales_by_the_number_of_cpus()
        => Assert.Equal(100, StatsMath.LinuxCpuPercent(0, 500, 0, 1000, 2), 3);

    [Fact]
    public void Network_rate_is_bytes_per_second_and_never_negative()
    {
        Assert.Equal(500, StatsMath.Rate(1_000, 2_000, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, StatsMath.Rate(5_000, 100, TimeSpan.FromSeconds(1)));   // counter reset
        Assert.Equal(0, StatsMath.Rate(0, 100, TimeSpan.Zero));
    }

    private static ContainerStatsResponse Stats(DateTime read, ulong cpu, ulong prevCpu, ulong rx, ulong tx) => new()
    {
        OSType = "windows",
        Read = read,
        PreRead = read.AddSeconds(-1),
        NumProcs = 2,
        CPUStats = new CPUStats { CPUUsage = new CPUUsage { TotalUsage = cpu } },
        PreCPUStats = new CPUStats { CPUUsage = new CPUUsage { TotalUsage = prevCpu } },
        MemoryStats = new MemoryStats { PrivateWorkingSet = 412_000_000, Limit = 750_000_000 },
        Networks = new Dictionary<string, NetworkStats> { ["eth0"] = new() { RxBytes = rx, TxBytes = tx } },
    };

    [Fact]
    public void The_sampler_turns_stats_into_cpu_memory_and_a_network_rate()
    {
        var sampler = new StatsSampler();
        var t = new DateTime(2026, 11, 30, 14, 0, 10, DateTimeKind.Utc);

        var first = sampler.Sample(Stats(t, 9_700_000, 1_000_000, 1_000, 1_000))!;
        var second = sampler.Sample(Stats(t.AddSeconds(2), 9_700_000, 1_000_000, 3_000, 1_000))!;

        Assert.Equal(43.5, first.CpuPercent, 3);
        Assert.Equal(412_000_000, first.MemoryBytes);
        Assert.Equal(750_000_000, first.MemoryLimitBytes);
        Assert.Equal(2u, first.Cores);
        Assert.Equal(0, first.NetworkBytesPerSecond);          // no previous reading to compare with yet
        Assert.Equal(1_000, second.NetworkBytesPerSecond);      // 2,000 more bytes over 2 seconds
    }

    [Fact]
    public void A_stats_message_without_a_read_time_is_skipped()
        => Assert.Null(new StatsSampler().Sample(new ContainerStatsResponse()));
}
