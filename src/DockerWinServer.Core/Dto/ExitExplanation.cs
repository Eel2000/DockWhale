using System.Globalization;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

public sealed record ExitExplanation(int ExitCode, DateTime AtUtc, int Failures, int Minutes, string? LastError)
{
    public string AtText => AtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    public string Summary => Failures > 1
        ? Strings.Why_ExitRestarts.Fmt(ExitCode, AtText, Failures - 1, Minutes)
        : Strings.Why_Exit.Fmt(ExitCode, AtText);
}
