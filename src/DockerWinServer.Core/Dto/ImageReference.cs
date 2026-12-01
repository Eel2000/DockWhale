using System.Globalization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

/// <summary>An image name split into what the engine's pull call wants: repository plus a tag (or a digest).</summary>
public sealed record ImageReference(string Repository, string Tag)
{
    public const string DefaultTag = "latest";

    /// <summary>The name as typed back to the user: "repo:tag", or "repo@sha256:..." for a digest.</summary>
    public string Display => Tag.StartsWith("sha256:", StringComparison.Ordinal) ? $"{Repository}@{Tag}" : $"{Repository}:{Tag}";

    /// <summary>
    /// Reads "name", "name:tag", "host:5000/name", "host:5000/name:tag" and "name@sha256:...". A colon only starts a tag
    /// when it comes after the last slash, so a registry port is not mistaken for one. Null when the text cannot be an image name.
    /// </summary>
    public static ImageReference? Parse(string? text)
    {
        var s = text?.Trim() ?? "";
        if (s.Length == 0 || s.Any(char.IsWhiteSpace) || s.StartsWith('/') || s.EndsWith('/')) return null;

        string repository, tag;
        var at = s.IndexOf('@');
        if (at >= 0)
        {
            repository = s[..at];
            tag = s[(at + 1)..];
            if (!Regex.IsMatch(tag, @"^sha256:[0-9a-fA-F]{64}$")) return null;
        }
        else
        {
            var colon = s.LastIndexOf(':');
            if (colon > s.LastIndexOf('/'))
            {
                repository = s[..colon];
                tag = s[(colon + 1)..];
            }
            else
            {
                repository = s;
                tag = DefaultTag;
            }
            if (!Regex.IsMatch(tag, @"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,127}$")) return null;
        }

        // Docker requires lower-case repository names; typing "Nginx" should work rather than fail at the registry.
        repository = repository.ToLowerInvariant();
        return IsRepository(repository) ? new ImageReference(repository, tag) : null;
    }

    // Docker's reference grammar: path components separated by "/", each alphanumerics joined by ".", "_", "__" or
    // runs of "-"; optionally preceded by a registry host (with a dot or port, or "localhost").
    private static bool IsRepository(string repository)
    {
        var parts = repository.Split('/');
        var start = 0;
        if (parts.Length > 1 && (parts[0].Contains('.') || parts[0].Contains(':') || parts[0] == "localhost"))
        {
            if (!Regex.IsMatch(parts[0], @"^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?)*(?::\d{1,5})?$")) return false;
            start = 1;
        }
        return parts.Skip(start).All(p => Regex.IsMatch(p, @"^[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*$"));
    }
}
