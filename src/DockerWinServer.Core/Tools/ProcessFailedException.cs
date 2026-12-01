using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>A command run through <see cref="ProcessRunner"/> exited with a non-zero code.</summary>
public sealed class ProcessFailedException(int exitCode, string detail)
    : Exception(UserText.Sanitize(Strings.Error_ProcessFailed.Fmt(exitCode, detail).TrimEnd()))
{
    public int ExitCode { get; } = exitCode;
}
