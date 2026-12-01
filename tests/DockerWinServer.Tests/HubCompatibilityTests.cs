namespace DockerWinServer.Tests;

public sealed class HubCompatibilityTests
{
    private static HubTag Tag(params (string Os, string Version)[] platforms) =>
        new("t", null, 0, platforms.Select(p => new HubPlatform(p.Os, "amd64", p.Version, 0)).ToList());

    [Theory]
    [InlineData("10.0.17763.5329", 17763, ImageRuns.SameBuild)]
    [InlineData("10.0.17763.5329", 20348, ImageRuns.NeedsHyperV)]
    [InlineData("10.0.20348.3328", 17763, ImageRuns.Unsupported)]
    public void A_windows_tag_is_judged_against_the_server_build(string imageVersion, int host, ImageRuns expected)
        => Assert.Equal(expected, HubCompatibility.Evaluate(Tag(("windows", imageVersion)), host));

    [Fact]
    public void A_tag_with_several_builds_takes_the_best_outcome()
    {
        var multi = Tag(("windows", "10.0.17763.1"), ("windows", "10.0.20348.1"));

        Assert.Equal(ImageRuns.SameBuild, HubCompatibility.Evaluate(multi, 20348));
        Assert.Equal(ImageRuns.SameBuild, HubCompatibility.Evaluate(multi, 17763));
        Assert.Equal(ImageRuns.NeedsHyperV, HubCompatibility.Evaluate(multi, 26100));
    }

    [Fact]
    public void Linux_tags_and_an_unknown_host_are_not_applicable()
    {
        Assert.Equal(ImageRuns.NotApplicable, HubCompatibility.Evaluate(Tag(("linux", "")), 17763));
        Assert.Equal(ImageRuns.NotApplicable, HubCompatibility.Evaluate(Tag(("windows", "10.0.17763.1")), null));
    }

    [Fact]
    public void Platform_text_names_the_servers_or_says_linux()
    {
        Assert.Equal("Windows Server 2019, Windows Server 2022",
            HubCompatibility.PlatformText(Tag(("windows", "10.0.17763.1"), ("windows", "10.0.20348.1"))));
        Assert.Equal("Linux", HubCompatibility.PlatformText(Tag(("linux", ""))));
    }
}
