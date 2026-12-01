using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>Reads the build-argument box: one NAME=value per line.</summary>
public static partial class BuildArgsParser
{
    [GeneratedRegex(@"^(?<name>[A-Za-z_][A-Za-z0-9_.\-]*)=(?<value>.*)$")]
    private static partial Regex Line();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]*$")]
    private static partial Regex StageName();

    public static (IReadOnlyDictionary<string, string> Args, IReadOnlyList<string> Errors) Parse(string? text)
    {
        var args = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var line in RunSpecParser.Lines(text))
        {
            if (Line().Match(line) is { Success: true } m) args[m.Groups["name"].Value] = m.Groups["value"].Value;
            else errors.Add(Strings.Images_Err_BuildArg.Fmt(line));
        }
        return (args, errors);
    }

    /// <summary>A stage name may be empty (build the last stage); otherwise it follows the Dockerfile's naming.</summary>
    public static bool IsValidStage(string? name) => string.IsNullOrWhiteSpace(name) || StageName().IsMatch(name.Trim());
}
