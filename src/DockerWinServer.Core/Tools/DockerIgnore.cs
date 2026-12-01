using System.Formats.Tar;
using System.Text;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

/// <summary>Reads a folder's .dockerignore so a build does not upload things the Dockerfile will never use.</summary>
public sealed class DockerIgnore
{
    private readonly List<(Regex Pattern, bool Negated)> _rules = [];

    public DockerIgnore(string? content)
    {
        foreach (var raw in (content ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var negated = line.StartsWith('!');
            if (negated) line = line[1..].Trim();
            line = line.Replace('\\', '/').Trim('/');
            if (line.Length == 0) continue;
            _rules.Add((new Regex(ToRegex(line), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), negated));
        }
    }

    // "*" stays inside one folder, "**" crosses folders, "?" is one character; a match also covers everything below it.
    private static string ToRegex(string pattern)
    {
        var sb = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                sb.Append(".*");
                i++;
                if (i + 1 < pattern.Length && pattern[i + 1] == '/') i++;
            }
            else if (c == '*') sb.Append("[^/]*");
            else if (c == '?') sb.Append("[^/]");
            else sb.Append(Regex.Escape(c.ToString()));
        }
        return sb.Append("(?:/.*)?$").ToString();
    }

    /// <summary>The last matching rule wins, as in Docker. <paramref name="relativePath"/> uses either slash.</summary>
    public bool IsIgnored(string relativePath)
    {
        var path = relativePath.Replace('\\', '/').Trim('/');
        var ignored = false;
        foreach (var (pattern, negated) in _rules)
            if (pattern.IsMatch(path)) ignored = !negated;
        return ignored;
    }
}
