using DockerWinServer.Core;

namespace DockerWinServer.Tests;

/// <summary>The Windows container rules behind "Image vs host" and "Runs on this host".</summary>
public sealed class WindowsBuildTests
{
    [Theory]
    [InlineData("10.0.20348.2762", 20348)]
    [InlineData("10.0.17763.5936", 17763)]
    [InlineData("10.0.14393.7159", 14393)]
    public void ParseBuild_reads_the_build_from_an_image_os_version(string osVersion, int expected)
        => Assert.Equal(expected, WindowsBuild.ParseBuild(osVersion));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a version")]
    public void ParseBuild_returns_null_when_there_is_no_build(string? osVersion)
        => Assert.Null(WindowsBuild.ParseBuild(osVersion));

    [Fact]
    public void ParseKernelBuild_reads_the_host_build_from_docker_info()
        => Assert.Equal(20348, WindowsBuild.ParseKernelBuild("10.0 20348 (20348.1.amd64fre.fe_release.210507-1500)"));

    [Fact]
    public void ParseOsBuildFull_reads_the_revision_from_the_os_string()
        => Assert.Equal("20348.2762",
            WindowsBuild.ParseOsBuildFull("Windows Server 2022 Datacenter Version 21H2 (OS Build 20348.2762)"));

    [Theory]
    [InlineData("windows", "10.0.20348.2762", 20348, ImageRuns.SameBuild)]
    [InlineData("windows", "10.0.20348.1", 20348, ImageRuns.SameBuild)]      // revision may differ: only the build matters
    [InlineData("windows", "10.0.17763.5936", 20348, ImageRuns.NeedsHyperV)] // older image on a newer host
    [InlineData("windows", "10.0.26100.1", 20348, ImageRuns.Unsupported)]    // newer image than the host
    [InlineData("linux", "", 20348, ImageRuns.NotApplicable)]
    [InlineData("windows", "10.0.20348.2762", null, ImageRuns.NotApplicable)] // host build unknown
    [InlineData("windows", "", 20348, ImageRuns.NotApplicable)]
    public void Runs_follows_the_build_rule(string os, string imageVersion, int? hostBuild, ImageRuns expected)
        => Assert.Equal(expected, WindowsBuild.Runs(os, imageVersion, hostBuild));

    [Theory]
    [InlineData("", "process", "process")]
    [InlineData("default", "process", "process")]
    [InlineData("hyperv", "process", "hyperv")]
    [InlineData("HyperV", "process", "hyperv")]
    [InlineData("process", "hyperv", "process")]
    [InlineData("", "", "")]
    public void NormalizeIsolation_uses_the_engine_default_when_unset(string container, string engine, string expected)
        => Assert.Equal(expected, WindowsBuild.NormalizeIsolation(container, engine));

    [Theory]
    [InlineData(ImageRuns.SameBuild, "process", Compat.Matches)]
    [InlineData(ImageRuns.SameBuild, "hyperv", Compat.HyperV)]
    [InlineData(ImageRuns.NeedsHyperV, "hyperv", Compat.HyperV)]
    [InlineData(ImageRuns.NeedsHyperV, "process", Compat.Mismatch)] // would fail to start
    [InlineData(ImageRuns.Unsupported, "hyperv", Compat.Mismatch)]  // Hyper-V cannot help with a newer image
    [InlineData(ImageRuns.Unsupported, "process", Compat.Mismatch)]
    [InlineData(ImageRuns.NotApplicable, "process", Compat.Unknown)]
    public void CompatFor_combines_the_build_rule_with_the_isolation_mode(ImageRuns runs, string isolation, Compat expected)
        => Assert.Equal(expected, WindowsBuild.CompatFor(runs, isolation));

    [Theory]
    [InlineData("running", "Up 3 hours", Compat.Matches, ContainerStateKind.Running)]
    [InlineData("restarting", "Restarting (1) 5 seconds ago", Compat.Matches, ContainerStateKind.Restarting)]
    [InlineData("exited", "Exited (0) 2 days ago", Compat.Matches, ContainerStateKind.Stopped)]
    [InlineData("exited", "Exited (137) 5 hours ago", Compat.Matches, ContainerStateKind.Failed)]
    [InlineData("exited", "Exited (0) 2 days ago", Compat.Mismatch, ContainerStateKind.Failed)]
    [InlineData("created", "Created", Compat.Unknown, ContainerStateKind.Stopped)]
    public void Classify_maps_engine_state_to_what_the_user_sees(string state, string status, Compat compat, ContainerStateKind expected)
        => Assert.Equal(expected, WindowsBuild.Classify(state, status, compat));

    [Theory]
    [InlineData(41, "41 s")]
    [InlineData(12 * 60, "12 min")]
    [InlineData(3 * 3600, "3 h")]
    [InlineData(3 * 86400, "3 d")]
    public void FormatUptime_uses_the_largest_whole_unit(int seconds, string expected)
    {
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, WindowsBuild.FormatUptime(now.AddSeconds(-seconds), now));
    }

    [Fact]
    public void FormatUptime_is_empty_when_the_container_is_not_running()
        => Assert.Equal("", WindowsBuild.FormatUptime(null, DateTime.UtcNow));

    [Fact]
    public void Container_item_exposes_display_text_and_pill_flags()
    {
        var item = new ContainerItem("abc123def4567890", "iis-legacy", "iis:ltsc2019", "exited", "Exited (0) 2 days ago", "8081→80",
            DateTime.Now, Project: "", Isolation: "process", Compat: Compat.Mismatch);

        Assert.Equal("abc123def456", item.ShortId);
        Assert.True(item.IsStateFailed);
        Assert.True(item.IsCompatMismatch);
        Assert.Equal("Failed", item.StateText);
        Assert.Equal("Build mismatch", item.CompatText);
        Assert.Equal("Process", item.IsolationText);
    }

    [Fact]
    public void Engine_info_builds_the_host_chip_text()
    {
        var info = new EngineInfo("28.1.1", "1.49", "Windows Server 2022 Datacenter Version 21H2 (OS Build 20348.2762) (windows/amd64)",
            "10.0 20348 (20348.1.amd64fre.fe_release.210507-1500)", "process", 11, 14, 9, "SRV-APP-02", 20348);

        Assert.Equal("Windows Server 2022", info.HostOsName);
        Assert.Equal("Windows Server 2022 · build 20348.2762", info.HostSummary);
        Assert.Equal("28.1", info.ShortVersion);
    }

    [Fact]
    public void Image_item_describes_how_it_runs_on_the_host()
    {
        var image = new ImageItem("sha256:aa11bb22cc33dd44", "iis", "windowsservercore-ltsc2019", 4_800_000_000, DateTime.Now,
            "10.0.17763.5936", ImageRuns.NeedsHyperV, "iis-legacy");

        Assert.Equal("iis:windowsservercore-ltsc2019", image.FullName);
        Assert.Equal("Needs Hyper-V", image.RunsText);
        Assert.True(image.IsRunsNeedsHyperV);
        Assert.Equal("Used by iis-legacy", image.UsedByText);
    }
}
