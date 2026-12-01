using System.Globalization;
using System.Text.Json;

namespace DockerWinServer.Core.Tools;

/// <summary>Reads Docker Hub's JSON. Parsed by hand so it stays safe for trimmed builds and tolerant of missing fields.</summary>
public static class HubResponseParser
{
    public static HubPage<HubRepository> ParseSearch(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var items = new List<HubRepository>();
        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in results.EnumerateArray())
            {
                var name = Text(r, "repo_name");
                if (name.Length == 0) continue;
                items.Add(new HubRepository(name, Text(r, "short_description"), (int)Number(r, "star_count"), Number(r, "pull_count"),
                    r.TryGetProperty("is_official", out var o) && o.ValueKind == JsonValueKind.True));
            }
        }
        return new HubPage<HubRepository>(items, (int)Number(root, "count"), HasNext(root));
    }

    public static HubPage<HubTag> ParseTags(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var items = new List<HubTag>();
        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in results.EnumerateArray())
            {
                var name = Text(t, "name");
                if (name.Length == 0) continue;

                var platforms = new List<HubPlatform>();
                if (t.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
                {
                    foreach (var i in images.EnumerateArray())
                    {
                        var os = Text(i, "os");
                        if (os.Length == 0 || os == "unknown") continue;   // attestation entries, not runnable images
                        platforms.Add(new HubPlatform(os, Text(i, "architecture"), Text(i, "os_version"), Number(i, "size")));
                    }
                }
                items.Add(new HubTag(name, Date(t, "last_updated"), Number(t, "full_size"), platforms));
            }
        }
        return new HubPage<HubTag>(items, (int)Number(root, "count"), HasNext(root));
    }

    private static bool HasNext(JsonElement root) =>
        root.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String && next.GetString()!.Length > 0;

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static long Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static DateTime? Date(JsonElement e, string name) =>
        DateTime.TryParse(Text(e, name), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
