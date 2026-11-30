namespace DockerWinServer.Core;

public enum ShellKind { Cmd, PowerShell }

/// <summary>The result of one command run inside a container.</summary>
public sealed record ExecResult(string Output, string Error, int ExitCode)
{
    public bool Succeeded => ExitCode == 0;

    /// <summary>Output and error text as one block, the way a terminal would show them.</summary>
    public string Combined => string.Join(Environment.NewLine, new[] { Output.TrimEnd(), Error.TrimEnd() }.Where(s => s.Length > 0));
}

public sealed record QuickCommand(string Command, ShellKind Shell);

public static class ShellCommands
{
    /// <summary>The argument list that runs <paramref name="command"/> in the chosen shell. No quoting tricks: the engine escapes each argument.</summary>
    public static string[] Build(ShellKind shell, string command) => shell switch
    {
        ShellKind.PowerShell => ["powershell", "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command],
        _ => ["cmd", "/c", command],
    };

    /// <summary>Shell commands worth one click on a server. They are commands, not prose, so they are not translated.</summary>
    public static IReadOnlyList<QuickCommand> Quick { get; } =
    [
        new("whoami /all", ShellKind.Cmd),
        new("ipconfig /all", ShellKind.Cmd),
        new("tasklist", ShellKind.Cmd),
        new("set", ShellKind.Cmd),
        new("Get-Process | Sort-Object CPU -Descending | Select-Object -First 10", ShellKind.PowerShell),
        new("Get-EventLog Application -Newest 20", ShellKind.PowerShell),
    ];
}
