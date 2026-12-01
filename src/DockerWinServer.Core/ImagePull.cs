using System.Globalization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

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

public static class ImageTags
{
    /// <summary>
    /// The Windows build an official image tag is made for ("ltsc2022" → 20348), or null when the tag does not say.
    /// Only a hint: the real build is known once the image is pulled.
    /// </summary>
    public static int? WindowsBuild(string tag)
    {
        var t = tag.ToLowerInvariant();
        if (t.Contains("ltsc2025")) return 26100;
        if (t.Contains("ltsc2022")) return 20348;
        if (t.Contains("ltsc2019") || t.Contains("1809")) return 17763;
        if (t.Contains("ltsc2016") || t.Contains("1607")) return 14393;
        return null;
    }
}

/// <summary>The sentence explaining what an image build means on this host (shared by the image list and the pull panel).</summary>
public static class ImageAdvice
{
    public static string For(ImageRuns runs, int? imageBuild, int? hostBuild) => runs switch
    {
        ImageRuns.NeedsHyperV => Strings.Images_Detail_NeedsHyperV.Fmt(imageBuild, hostBuild),
        ImageRuns.Unsupported => Strings.Images_Detail_Unsupported.Fmt(imageBuild, hostBuild),
        ImageRuns.SameBuild => Strings.Images_Detail_Ok.Fmt(imageBuild),
        _ => "",
    };

    /// <summary>The advice for an official Windows tag against this host, or "" when the tag does not name a build.</summary>
    public static string ForTag(string tag, int? hostBuild)
    {
        if (ImageTags.WindowsBuild(tag) is not { } build) return "";
        var runs = Core.WindowsBuild.Runs("windows", $"10.0.{build}.0", hostBuild);
        return For(runs, build, hostBuild);
    }
}

/// <summary>
/// Folds the engine's per-layer pull messages into one progress figure. A layer is half download, half extraction;
/// layers weigh in by size, or equally while their size is not known yet.
/// </summary>
public sealed class PullProgress
{
    private sealed class Layer
    {
        public double Download;   // 0..1
        public double Extract;    // 0..1
        public long Total;
        public bool Done;
        public double Fraction => Done ? 1 : (Download + Extract) / 2;
    }

    private readonly Dictionary<string, Layer> _layers = [];

    public int LayerCount => _layers.Count;
    public int DoneCount => _layers.Values.Count(l => l.Done);

    /// <summary>0 to 100.</summary>
    public double Percent
    {
        get
        {
            if (_layers.Count == 0) return 0;
            var known = _layers.Values.Where(l => l.Total > 0).Select(l => (double)l.Total).DefaultIfEmpty(0).Average();
            double weighted = 0, sum = 0;
            foreach (var l in _layers.Values)
            {
                var w = l.Total > 0 ? l.Total : Math.Max(1, known);
                weighted += l.Fraction * w;
                sum += w;
            }
            return sum == 0 ? 0 : Math.Round(weighted / sum * 100, 1);
        }
    }

    /// <summary>Feeds one message. An error message is returned so the caller can fail the pull; null otherwise.</summary>
    public string? Apply(string? id, string? status, long current, long total, string? error)
    {
        if (!string.IsNullOrWhiteSpace(error)) return error;
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(status)) return null;

        // Lines without a layer id ("Pulling from library/nginx") and the final "Digest:" lines carry no layer.
        if (!Regex.IsMatch(id, "^[0-9a-f]{6,}$")) return null;

        if (!_layers.TryGetValue(id, out var layer)) _layers[id] = layer = new Layer();
        var fraction = total > 0 ? Math.Clamp((double)current / total, 0, 1) : 0;

        switch (status)
        {
            case var s when s.StartsWith("Downloading", StringComparison.OrdinalIgnoreCase):
                layer.Download = fraction;
                if (total > 0) layer.Total = total;
                break;
            case var s when s.StartsWith("Download complete", StringComparison.OrdinalIgnoreCase)
                         || s.StartsWith("Verifying", StringComparison.OrdinalIgnoreCase):
                layer.Download = 1;
                break;
            case var s when s.StartsWith("Extracting", StringComparison.OrdinalIgnoreCase):
                layer.Download = 1;
                layer.Extract = fraction;
                break;
            case var s when s.StartsWith("Pull complete", StringComparison.OrdinalIgnoreCase)
                         || s.StartsWith("Already exists", StringComparison.OrdinalIgnoreCase):
                layer.Done = true;
                break;
        }
        return null;
    }

    public string? Apply(JSONMessage m) =>
        Apply(m.ID, m.Status, m.Progress?.Current ?? 0, m.Progress?.Total ?? 0, m.Error?.Message);
}

public static class PullErrors
{
    /// <summary>A short, plain-words reason for a failed pull, based on what the registry or engine said.</summary>
    public static string Describe(string? raw)
    {
        var text = raw ?? "";
        bool Has(string s) => text.Contains(s, StringComparison.OrdinalIgnoreCase);

        if (Has("manifest unknown") || Has("not found") || Has("no such image") || Has("repository does not exist"))
            return Strings.Pull_Err_NotFound;
        if (Has("denied") || Has("unauthorized") || Has("authentication required") || Has("requires authentication"))
            return Strings.Pull_Err_Denied;
        if (Has("no matching manifest") || Has("no matching platform"))
            return Strings.Pull_Err_Platform;
        if (Has("no such host") || Has("timeout") || Has("timed out") || Has("connection refused") || Has("dial tcp") || Has("tls"))
            return Strings.Pull_Err_Offline;
        return UserText.Sanitize(text.Length > 0 ? text : Strings.Pull_Err_Unknown);
    }
}
