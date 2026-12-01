using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>The search and level filter on one container's log, including the optional regular-expression search.</summary>
public static class ContainerLogFilter
{
    /// <summary>
    /// "Warnings" means warnings and errors; "Errors" means errors only. A regex that does not compile is reported
    /// through <c>PatternValid</c> and the text filter is skipped, so a half-typed pattern never empties the log.
    /// </summary>
    public static (Func<LogLine, bool> Predicate, bool PatternValid) Create(string search, bool useRegex, LogLevelFilter level)
    {
        Func<string, bool>? text = null;
        var valid = true;

        if (search.Length > 0)
        {
            if (useRegex)
            {
                try
                {
                    // A timeout keeps a pathological pattern from freezing the window while the log scrolls.
                    var regex = new Regex(search, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                    text = s =>
                    {
                        try { return regex.IsMatch(s); }
                        catch (RegexMatchTimeoutException) { return false; }
                    };
                }
                catch (ArgumentException)
                {
                    valid = false;
                }
            }
            else
            {
                text = s => s.Contains(search, StringComparison.OrdinalIgnoreCase);
            }
        }

        bool LevelOk(LogLine l) => level switch
        {
            LogLevelFilter.Errors => l.IsError,
            LogLevelFilter.Warnings => !l.IsInfo,
            _ => true,
        };

        return (l => LevelOk(l) && (text is null || text(l.Message)), valid);
    }
}
