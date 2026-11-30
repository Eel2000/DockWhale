using DockerWinServer.App.ViewModels;
using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class ContainerDetailViewModelTests
{
    private static ContainerItem Item(string state = "running") =>
        new("abc", "shop-api", "img", state, "Up", "8080 → 80", DateTime.UtcNow, "shop");

    private static ContainerDetailViewModel Create(ContainerItem? item = null) =>
        new(new DockerService(), item ?? Item(), work => work(), () => { }, () => Task.CompletedTask);

    private static LogLine Line(string text) => LogParser.Parse(text, "shop-api");

    [Fact]
    public void Tabs_are_exclusive()
    {
        var vm = Create();
        Assert.True(vm.IsTabLogs);

        vm.SelectTabCommand.Execute("3");

        Assert.True(vm.IsTabExec);
        Assert.False(vm.IsTabLogs);
    }

    [Fact]
    public void Level_filter_keeps_warnings_and_errors_and_search_narrows_further()
    {
        var vm = Create();
        vm.Logs.AddLines([Line("info: started"), Line("warn: slow"), Line("fail: boom")]);
        Assert.Equal(3, vm.Logs.Lines.Count);

        vm.Logs.Level = LogLevelFilter.Warnings;
        Assert.Equal(2, vm.Logs.Lines.Count);

        vm.Logs.Search = "boom";
        Assert.Single(vm.Logs.Lines);
        Assert.True(vm.Logs.HasMatchText);
    }

    [Fact]
    public void A_half_typed_regex_flags_the_pattern_but_keeps_the_log()
    {
        var vm = Create();
        vm.Logs.AddLines([Line("info: started"), Line("fail: boom")]);
        vm.Logs.UseRegex = true;

        vm.Logs.Search = "(unclosed";

        Assert.True(vm.Logs.HasPatternError);
        Assert.Equal(2, vm.Logs.Lines.Count);
    }

    [Fact]
    public void Paused_log_counts_new_lines_and_catches_up_on_resume()
    {
        var vm = Create();
        vm.Logs.AddLines([Line("info: one")]);
        vm.Logs.IsPaused = true;

        vm.Logs.AddLines([Line("info: two"), Line("info: three")]);

        Assert.Single(vm.Logs.Lines);
        Assert.Equal(2, vm.Logs.NewLines);
        Assert.True(vm.Logs.HasNewLines);

        vm.Logs.IsPaused = false;

        Assert.Equal(3, vm.Logs.Lines.Count);
        Assert.Equal(0, vm.Logs.NewLines);
    }

    [Fact]
    public void Exit_explanation_follows_the_log_and_the_events()
    {
        var vm = Create();
        var now = DateTime.UtcNow;
        vm.SetEvents([
            HostEvents.From("container", "start", "shop-api", "0", now.AddSeconds(-30))!,
            HostEvents.From("container", "die", "shop-api", "1", now.AddSeconds(-20))!,
        ]);
        Assert.True(vm.HasWhy);

        vm.Logs.AddLines([Line("fail: Login failed for user")]);

        Assert.True(vm.HasWhyError);
        Assert.Contains("Login failed", vm.WhyError);
    }

    [Fact]
    public void Secret_environment_values_stay_masked_until_revealed()
    {
        var vm = Create();
        var info = new ContainerInfo("abc", "shop-api", "img", "process", "", "No", "nat", DateTime.UtcNow, "", "running", 0, 0, null, "",
            [], [new EnvVariable("API_KEY", "s3cret", true), new EnvVariable("MODE", "prod", false)]);
        vm.SetInfo(info, "{}");

        var secret = vm.EnvRows.Single(r => r.Name == "API_KEY");
        Assert.DoesNotContain("s3cret", secret.DisplayValue);

        secret.ToggleCommand.Execute(null);

        Assert.Equal("s3cret", secret.DisplayValue);
        Assert.Equal("prod", vm.EnvRows.Single(r => r.Name == "MODE").DisplayValue);
    }

    [Fact]
    public void Exec_cannot_run_in_a_stopped_container()
    {
        var vm = Create(Item("exited"));
        vm.Exec.Command = "whoami";

        Assert.False(vm.Exec.RunCommand.CanExecute(null));
        Assert.True(vm.Exec.ShowNotRunning);
    }

    [Fact]
    public void Exec_quick_command_switches_shell_and_fills_the_box()
    {
        var vm = Create();
        var quick = ShellCommands.Quick.First(q => q.Shell == ShellKind.PowerShell);

        vm.Exec.UseQuickCommand.Execute(quick);

        Assert.True(vm.Exec.IsPowerShell);
        Assert.Equal(quick.Command, vm.Exec.Command);
        Assert.True(vm.Exec.RunCommand.CanExecute(null));
    }

    [Fact]
    public void Stats_window_follows_the_selected_range()
    {
        var vm = Create();
        var now = DateTime.UtcNow;
        for (var i = 0; i < 40; i++)
            vm.Stats.AddSample(new StatsSample(now.AddMinutes(i - 40), 10, 1000, 4000, 0, 2));

        Assert.True(vm.Stats.IsRange5);               // the default window is 5 minutes
        Assert.True(vm.Stats.CpuValues.Count <= 6);

        vm.Stats.SetRange60Command.Execute(null);
        Assert.Equal(40, vm.Stats.CpuValues.Count);
        Assert.Equal(4000, vm.Stats.MemoryMax);
    }

    [Fact]
    public void Browser_button_needs_a_running_container_with_a_published_port()
    {
        Assert.False(Create(Item("exited")).CanOpenBrowser);
        var noPort = new ContainerItem("abc", "x", "img", "running", "Up", "", DateTime.UtcNow);
        Assert.False(Create(noPort).CanOpenBrowser);
    }
}
