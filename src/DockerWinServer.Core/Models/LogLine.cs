using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

/// <summary>One line of a container's log, with the container it came from.</summary>
public sealed record LogLine(DateTime Time, string Container, LogSeverity Severity, string Message, int Series)
{
    /// <summary>Local time of day, as in the mockup (14:03:44).</summary>
    public string TimeText => Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    // Log level names are what the application itself writes: shown as-is, not translated.
    public string SeverityText => Severity switch { LogSeverity.Error => "ERROR", LogSeverity.Warn => "WARN", _ => "INFO" };

    public bool IsError => Severity == LogSeverity.Error;
    public bool IsWarn => Severity == LogSeverity.Warn;
    public bool IsInfo => Severity == LogSeverity.Info;

    // Each container keeps one of five colours; the view maps these to theme-aware brushes.
    public bool IsSeries0 => Series == 0;
    public bool IsSeries1 => Series == 1;
    public bool IsSeries2 => Series == 2;
    public bool IsSeries3 => Series == 3;
    public bool IsSeries4 => Series == 4;
}
