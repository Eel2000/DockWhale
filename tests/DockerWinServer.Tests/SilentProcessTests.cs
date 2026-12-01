using System.Diagnostics;

namespace DockerWinServer.Tests;

public sealed class SilentProcessTests
{
    [Fact]
    public void Commands_never_show_a_window()
    {
        var info = SilentProcess.CreateStartInfo("powershell.exe", ["-NoProfile"]);

        Assert.True(info.CreateNoWindow);
        Assert.False(info.UseShellExecute);
        Assert.Equal(ProcessWindowStyle.Hidden, info.WindowStyle);
    }

    [Fact]
    public void Output_and_input_are_captured_so_nothing_reaches_a_console()
    {
        var info = SilentProcess.CreateStartInfo("docker.exe", []);

        Assert.True(info.RedirectStandardOutput);
        Assert.True(info.RedirectStandardError);
        Assert.True(info.RedirectStandardInput);
    }

    [Fact]
    public void Each_argument_stays_one_argument_even_with_spaces()
    {
        var info = SilentProcess.CreateStartInfo("docker.exe", ["compose", "-f", @"C:\My Stacks\shop app\compose.yml", "up"]);

        Assert.Equal(["compose", "-f", @"C:\My Stacks\shop app\compose.yml", "up"], info.ArgumentList);
    }

    [Fact]
    public void Folder_and_environment_are_passed_on()
    {
        var info = SilentProcess.CreateStartInfo("docker.exe", [], @"C:\work", new Dictionary<string, string> { ["DOCKER_HOST"] = "npipe:////./pipe/docker_engine" });

        Assert.Equal(@"C:\work", info.WorkingDirectory);
        Assert.Equal("npipe:////./pipe/docker_engine", info.Environment["DOCKER_HOST"]);
    }

    [Fact]
    public async Task A_real_command_runs_and_is_captured_without_a_window()
    {
        // cmd.exe is a console program: this is exactly the case that used to pop a console window up from a windowed app.
        using var process = new Process { StartInfo = SilentProcess.CreateStartInfo("cmd.exe", ["/c", "echo hello & exit 3"]) };
        process.Start();
        process.StandardInput.Close();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.Contains("hello", output);
        Assert.Equal(3, process.ExitCode);
    }
}
