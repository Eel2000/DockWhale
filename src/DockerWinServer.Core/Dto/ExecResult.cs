namespace DockerWinServer.Core.Dto;

/// <summary>The result of one command run inside a container.</summary>
public sealed record ExecResult(string Output, string Error, int ExitCode)
{
    public bool Succeeded => ExitCode == 0;

    /// <summary>Output and error text as one block, the way a terminal would show them.</summary>
    public string Combined => string.Join(Environment.NewLine, new[] { Output.TrimEnd(), Error.TrimEnd() }.Where(s => s.Length > 0));
}
