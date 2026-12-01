using System.Diagnostics;
using System.Text;

namespace DockerWinServer.Core.Tools;

/// <summary>
/// Start settings for every command DockWhale runs behind the scenes. A windowed app that starts a console program
/// otherwise gets a console window for it, so these commands must never show one.
/// </summary>
public static class SilentProcess
{
    public static ProcessStartInfo CreateStartInfo(
        string fileName, IEnumerable<string> arguments, string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,                       // no console window, ever
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,                // so the child never waits on a keyboard that does not exist
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // Each argument is quoted on its own, so paths with spaces stay one argument.
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        if (!string.IsNullOrEmpty(workingDirectory)) info.WorkingDirectory = workingDirectory;
        if (environment is not null)
            foreach (var (key, value) in environment) info.Environment[key] = value;
        return info;
    }
}
