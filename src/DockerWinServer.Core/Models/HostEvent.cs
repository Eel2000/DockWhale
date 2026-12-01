using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

/// <summary>One entry of the "Host event timeline".</summary>
/// <param name="Action">Docker's own action name ("die", "start"...), kept so code can reason about events whose Verb is translated text.</param>
public sealed record HostEvent(DateTime Time, string Verb, string Subject, HostEventKind Kind, string Container = "", int ExitCode = 0, string Action = "")
{
    public bool IsGood => Kind == HostEventKind.Good;
    public bool IsBad => Kind == HostEventKind.Bad;
    public bool IsInfo => Kind == HostEventKind.Info;

    /// <summary>"14:03:53" for today, "Yesterday", or the date for anything older.</summary>
    public string TimeText => TimeLabel(Time, DateTime.Now);

    public static string TimeLabel(DateTime time, DateTime now)
    {
        var local = time.ToLocalTime();
        var today = now.Date;
        return local.Date == today ? local.ToString("HH:mm:ss", CultureInfo.CurrentCulture)
            : local.Date == today.AddDays(-1) ? Strings.Time_Yesterday
            : local.ToString("d MMM", CultureInfo.CurrentCulture);
    }
}
