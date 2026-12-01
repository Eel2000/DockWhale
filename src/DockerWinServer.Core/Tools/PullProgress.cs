using System.Globalization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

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
