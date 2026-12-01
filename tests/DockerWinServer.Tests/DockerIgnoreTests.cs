namespace DockerWinServer.Tests;

public sealed class DockerIgnoreTests
{
    [Fact]
    public void Nothing_is_ignored_without_rules()
    {
        var ignore = new DockerIgnore(null);
        Assert.False(ignore.IsIgnored("src/app.cs"));
    }

    [Theory]
    [InlineData("bin", "bin/Debug/app.dll", true)]
    [InlineData("bin", "src/bin/x.dll", false)]
    [InlineData("*.log", "debug.log", true)]
    [InlineData("*.log", "logs/debug.log", false)]
    [InlineData("**/*.log", "logs/deep/debug.log", true)]
    [InlineData("**/*.log", "debug.log", true)]
    [InlineData("temp?", "temp1", true)]
    [InlineData("temp?", "temp12", false)]
    [InlineData("# comment", "anything", false)]
    public void Patterns_follow_dockerignore_rules(string pattern, string path, bool ignored)
        => Assert.Equal(ignored, new DockerIgnore(pattern).IsIgnored(path));

    [Fact]
    public void A_later_exception_wins_over_an_earlier_rule()
    {
        var ignore = new DockerIgnore("*.md\n!README.md");
        Assert.True(ignore.IsIgnored("notes.md"));
        Assert.False(ignore.IsIgnored("README.md"));
    }

    [Fact]
    public void Backslashes_in_paths_and_rules_are_treated_as_slashes()
        => Assert.True(new DockerIgnore("obj\\Debug").IsIgnored("obj\\Debug\\x.dll"));
}
