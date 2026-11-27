using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class ComposeTests
{
    [Fact]
    public void ParseChecksum_reads_the_published_sha256_line()
    {
        const string line = "7a0e8c884521adfb5dbf7c6250f89172cd7f5cb68ce284c401cc3fe1a116f988 *docker-compose-windows-x86_64.exe";
        Assert.Equal("7a0e8c884521adfb5dbf7c6250f89172cd7f5cb68ce284c401cc3fe1a116f988", ComposeInstaller.ParseChecksum(line));
    }

    [Theory]
    [InlineData("<html>404 not found</html>")]
    [InlineData("")]
    [InlineData("tooshort abc123")]
    public void ParseChecksum_rejects_anything_that_is_not_a_sha256(string content)
        => Assert.Null(ComposeInstaller.ParseChecksum(content));

    [Fact]
    public void ParseList_reads_compose_ls_json_and_sorts_by_name()
    {
        const string json = """
            [{"Name":"web","Status":"running(2)","ConfigFiles":"C:\\apps\\web\\compose.yml"},
             {"Name":"db","Status":"exited(1)","ConfigFiles":"C:\\apps\\db\\compose.yml"}]
            """;
        var stacks = ComposeService.ParseList(json);

        Assert.Equal(["db", "web"], stacks.Select(s => s.Name));
        Assert.False(stacks[0].IsRunning);
        Assert.True(stacks[1].IsRunning);
        Assert.Equal(@"C:\apps\web\compose.yml", stacks[1].ConfigFiles);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void ParseList_tolerates_empty_or_unexpected_json(string json)
        => Assert.Empty(ComposeService.ParseList(json));

    [Theory]
    [InlineData("npipe://./pipe/docker_engine", null)]
    [InlineData("", null)]
    [InlineData("npipe://./pipe/other", "npipe:////./pipe/other")]
    [InlineData("tcp://10.0.0.5:2376", "tcp://10.0.0.5:2376")]
    public void ToDockerHost_converts_endpoints_for_the_docker_cli(string endpoint, string? expected)
        => Assert.Equal(expected, ComposeService.ToDockerHost(endpoint));

    [Fact]
    public void PickLatestZip_compares_versions_numerically_not_alphabetically()
        => Assert.Equal("docker-27.10.0.zip",
            EngineInstaller.PickLatestZip("docker-9.9.9.zip docker-27.5.1.zip docker-27.10.0.zip docker-27.9.9.zip"));

    [Fact]
    public void PickLatestZip_returns_null_when_nothing_matches()
        => Assert.Null(EngineInstaller.PickLatestZip("<html>no archives here</html>"));
}
