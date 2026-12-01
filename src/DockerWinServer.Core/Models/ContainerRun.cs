using System.Globalization;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

/// <summary>One continuous run of a container: from a start event to the die event that ended it.</summary>
public sealed record ContainerRun(DateTime StartUtc, TimeSpan Duration, int ExitCode, bool StillRunning)
{
    public string DurationText => WindowsBuild.FormatUptime(StartUtc, StartUtc + Duration);

    /// <summary>"9 s, exit 1" or "running" for the run that is still going.</summary>
    public string Label => StillRunning ? Strings.Runs_Running.Fmt(DurationText) : Strings.Runs_Ended.Fmt(DurationText, ExitCode);

    public string StartText => StartUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
    public bool Failed => !StillRunning && ExitCode != 0;
}
