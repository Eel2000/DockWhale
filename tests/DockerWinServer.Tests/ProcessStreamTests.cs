using System.Diagnostics;
using System.Reactive.Linq;
using DockerWinServer.Core;

namespace DockerWinServer.Tests;

/// <summary>
/// Exercises the ProcessX-backed command streaming through the public ComposeService, using fake "docker"
/// batch scripts. Covers the behaviours that matter for 'docker compose': stderr is merged into the stream,
/// paths with spaces survive as single arguments, DOCKER_HOST is passed through, failures surface, and
/// disposing the subscription stops the child process.
/// </summary>
public sealed class ProcessStreamTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dws tests " + Guid.NewGuid().ToString("N")[..8]);

    public ProcessStreamTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string Script(string name, params string[] lines)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "@echo off\r\n" + string.Join("\r\n", lines) + "\r\n");
        return path;
    }

    private string EchoScript(string name = "fake docker.cmd") => Script(name,
        "echo ARGS: %*",
        "echo DOCKER_HOST=%DOCKER_HOST%",
        "echo to-stderr 1>&2",
        "exit /b %FAKE_EXIT%");

    private static async Task<List<string>> Collect(IObservable<string> stream)
    {
        var lines = new List<string>();
        await stream.Do(lines.Add).LastOrDefaultAsync();
        return lines;
    }

    [Fact]
    public async Task Merges_stderr_into_the_stream_and_keeps_spaced_paths_as_one_argument()
    {
        Environment.SetEnvironmentVariable("FAKE_EXIT", "0");
        var yml = Path.Combine(_dir, "my app.yml");
        File.WriteAllText(yml, "services: {}");

        var lines = await Collect(new ComposeService(EchoScript()).Up(yml));

        Assert.Contains(lines, l => l.Contains("to-stderr"));
        Assert.Contains(lines, l => l.Contains($"\"{yml}\""));
        Assert.Contains(lines, l => l.Contains("compose") && l.Contains("up") && l.Contains("-d"));
    }

    [Fact]
    public async Task Runs_an_executable_whose_own_path_contains_spaces()
    {
        Environment.SetEnvironmentVariable("FAKE_EXIT", "0");
        var lines = await Collect(new ComposeService(EchoScript("my docker.cmd")).Down("web"));
        Assert.Contains(lines, l => l.StartsWith("ARGS:") && l.Contains("-p") && l.Contains("web") && l.Contains("down"));
    }

    [Fact]
    public async Task Passes_a_non_default_endpoint_as_DOCKER_HOST()
    {
        Environment.SetEnvironmentVariable("FAKE_EXIT", "0");
        var lines = await Collect(new ComposeService(EchoScript(), "npipe://./pipe/other").Down("web"));
        Assert.Contains("DOCKER_HOST=npipe:////./pipe/other", lines);
    }

    [Fact]
    public async Task A_non_zero_exit_code_surfaces_as_an_error_with_the_last_output_lines()
    {
        Environment.SetEnvironmentVariable("FAKE_EXIT", "3");
        var ex = await Assert.ThrowsAsync<ProcessFailedException>(
            () => Collect(new ComposeService(EchoScript()).Down("web")));

        Assert.Equal(3, ex.ExitCode);
        Assert.Contains("3", ex.Message);
        Assert.Contains("to-stderr", ex.Message);
    }

    [Fact]
    public async Task Disposing_the_subscription_stops_the_child_process()
    {
        var slow = Script("slow docker.cmd", "echo started", "ping -n 60 127.0.0.1 >nul", "echo finished");
        static string Describe(IEnumerable<Process> ps) =>
            string.Join(", ", ps.Select(p => { try { return $"pid {p.Id} started {p.StartTime:HH:mm:ss.fff}"; } catch { return $"pid {p.Id}"; } }));

        var beforeIds = Process.GetProcessesByName("PING").Select(p => p.Id).ToHashSet();

        // Only processes that appeared during this test count: a stray ping from elsewhere must not matter.
        List<Process> NewPings() => Process.GetProcessesByName("PING").Where(p => !beforeIds.Contains(p.Id)).ToList();

        static async Task<bool> WaitUntil(Func<bool> condition, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (condition()) return true;
                await Task.Delay(100);
            }
            return condition();
        }

        var lines = new List<string>();
        var subscription = new ComposeService(slow).Down("x").Subscribe(lines.Add);

        // Cancel mid-run, like a user stopping a deploy: wait until the long-running child really exists first.
        // (Cancelling in the same instant the script spawns it would race the tree-kill against process creation.)
        Assert.True(await WaitUntil(() => NewPings().Count > 0, TimeSpan.FromSeconds(10)), "The child process never started.");
        subscription.Dispose();

        var stopped = await WaitUntil(() => NewPings().Count == 0, TimeSpan.FromSeconds(10));
        Assert.True(stopped, $"The child process was left running: {Describe(NewPings())}. Pre-existing: {beforeIds.Count}.");
        Assert.Contains("started", lines);
    }
}
