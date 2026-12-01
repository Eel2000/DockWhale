namespace DockerWinServer.Tests;

public sealed class WindowsVersionErrorsTests
{
    // The message the engine gave on a Windows Server 2019 host for micdenny/rabbitmq-windows.
    private const string FromTheEngine = "a Windows version 10.0.20348-based image is incompatible with a 10.0.17763 host";

    [Fact]
    public void The_engine_message_names_both_servers_and_suggests_a_tag()
    {
        var text = WindowsVersionErrors.TryDescribe(FromTheEngine);

        Assert.NotNull(text);
        Assert.Contains("Windows Server 2022", text);
        Assert.Contains("Windows Server 2019", text);
        Assert.Contains("ltsc2019", text);
        Assert.DoesNotContain("10.0.", text);
    }

    [Fact]
    public void The_message_is_found_inside_a_longer_error()
    {
        var text = WindowsVersionErrors.TryDescribe("Error response from daemon: " + FromTheEngine + ": unknown");
        Assert.NotNull(text);
    }

    [Fact]
    public void An_unknown_build_is_named_by_its_number_and_gets_no_tag_suggestion()
    {
        var text = WindowsVersionErrors.TryDescribe("a Windows version 10.0.30000-based image is incompatible with a 10.0.22631 host");

        Assert.NotNull(text);
        Assert.Contains("30000", text);
        Assert.Contains("22631", text);
        Assert.DoesNotContain("ltsc", text);
    }

    [Fact]
    public void The_container_os_mismatch_error_is_explained()
        => Assert.NotNull(WindowsVersionErrors.TryDescribe("hcs::CreateComputeSystem: The container operating system does not match the host operating system."));

    [Theory]
    [InlineData("")]
    [InlineData("manifest unknown")]
    [InlineData("connection refused")]
    public void Other_errors_are_left_alone(string raw) => Assert.Null(WindowsVersionErrors.TryDescribe(raw));

    [Fact]
    public void Pull_and_run_both_use_the_explanation()
    {
        Assert.Equal(WindowsVersionErrors.TryDescribe(FromTheEngine), PullErrors.Describe(FromTheEngine));
        Assert.Equal(WindowsVersionErrors.TryDescribe(FromTheEngine), RunErrors.Describe(FromTheEngine));
    }

    [Theory]
    [InlineData(14393, "Windows Server 2016", "ltsc2016")]
    [InlineData(17763, "Windows Server 2019", "ltsc2019")]
    [InlineData(20348, "Windows Server 2022", "ltsc2022")]
    [InlineData(26100, "Windows Server 2025", "ltsc2025")]
    public void Known_builds_have_a_name_and_a_tag(int build, string name, string tag)
    {
        Assert.Equal(name, WindowsReleases.Name(build));
        Assert.Equal(tag, WindowsReleases.LtscTag(build));
    }

    [Fact]
    public void An_unknown_build_has_no_tag() => Assert.Null(WindowsReleases.LtscTag(12345));
}
