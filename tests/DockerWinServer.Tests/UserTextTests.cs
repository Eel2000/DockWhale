using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Tests;

/// <summary>Users must never see how the local engine is reached (the Windows named pipe).</summary>
public sealed class UserTextTests
{
    [Theory]
    [InlineData(@"error during connect: open //./pipe/docker_engine: The system cannot find the file specified.")]
    [InlineData(@"cannot reach npipe:////./pipe/docker_engine")]
    [InlineData(@"cannot reach npipe://./pipe/docker_engine")]
    [InlineData(@"pipe \\.\pipe\docker_engine is busy")]
    [InlineData(@"open \\.\PIPE\Docker_Engine")]
    public void Sanitize_removes_every_spelling_of_a_pipe_path(string raw)
    {
        var clean = UserText.Sanitize(raw);

        Assert.DoesNotContain("pipe/", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"pipe\", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("docker_engine", clean, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Strings.Connection_LocalEngine, clean);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Compose file not found: C:\\apps\\web\\compose.yml")]
    [InlineData("tcp://10.0.0.5:2376 refused the connection")]
    public void Sanitize_leaves_ordinary_text_untouched(string text)
        => Assert.Equal(text, UserText.Sanitize(text));

    [Fact]
    public void Sanitize_handles_null()
        => Assert.Equal("", UserText.Sanitize(null));

    [Theory]
    [InlineData("npipe://./pipe/docker_engine", true)]
    [InlineData("npipe:////./pipe/docker_engine", true)]
    [InlineData("tcp://server:2376", false)]
    public void IsLocalEndpoint_recognises_named_pipes(string endpoint, bool expected)
        => Assert.Equal(expected, UserText.IsLocalEndpoint(endpoint));

    [Fact]
    public void DescribeEndpoint_says_this_server_for_local_and_the_address_for_remote()
    {
        Assert.Equal(Strings.Connection_ThisServer, UserText.DescribeEndpoint(DockerService.DefaultPipe));
        Assert.Equal("tcp://server:2376", UserText.DescribeEndpoint("tcp://server:2376"));
    }

    [Fact]
    public void A_failed_command_message_never_exposes_the_pipe()
    {
        var ex = new ProcessFailedException(1, @"error during connect: open //./pipe/docker_engine: The system cannot find the file specified.");

        Assert.DoesNotContain("docker_engine", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Strings.Connection_LocalEngine, ex.Message);
    }

    [Fact]
    public async Task Connecting_to_a_missing_local_engine_gives_a_plain_message()
    {
        if (File.Exists(@"\\.\pipe\docker_engine")) return; // a real engine is running here, nothing to assert

        using var docker = new DockerService();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => docker.ConnectAsync());

        Assert.Equal(Strings.Error_EngineNotRunning, ex.Message);
        Assert.DoesNotContain("pipe", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Host_readiness_rows_never_mention_the_pipe()
    {
        foreach (var check in HostReadiness.Run())
        {
            Assert.DoesNotContain("pipe", check.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pipe", check.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pipe", check.Fix ?? "", StringComparison.OrdinalIgnoreCase);
        }
    }
}
