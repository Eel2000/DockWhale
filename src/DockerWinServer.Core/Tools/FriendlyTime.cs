using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static partial class FriendlyTime
{
    /// <summary>"13:41" for today, "Yesterday 13:41", or "24 Nov 13:41".</summary>
    public static string Describe(DateTime utc, DateTime now)
    {
        var local = utc.ToLocalTime();
        var clock = local.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (local.Date == now.Date) return clock;
        if (local.Date == now.Date.AddDays(-1)) return $"{Strings.Time_Yesterday} {clock}";
        return $"{local.ToString("d MMM", CultureInfo.CurrentCulture)} {clock}";
    }
}
