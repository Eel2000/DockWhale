using System.Text.RegularExpressions;
using System.Xml.Linq;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Tests;

/// <summary>
/// Guardrails for the central string resources, so the conventions in Strings.resx are enforced by the build
/// instead of by memory: key naming, placeholders, translator comments, dead keys and translation parity.
/// </summary>
public sealed partial class ResourceTests
{
    private static readonly string Root = FindRepoRoot();
    private static readonly string ResourceDir = Path.Combine(Root, "src", "DockerWinServer.Core", "Resources");

    private sealed record Entry(string Key, string Value, string? Comment);

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*(_[A-Z][A-Za-z0-9]*)+$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex PlaceholderPattern();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DockerWinServer.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (DockerWinServer.slnx) not found.");
    }

    private static List<Entry> Load(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .Select(d => new Entry(
                d.Attribute("name")!.Value,
                d.Element("value")?.Value ?? "",
                d.Element("comment")?.Value))
            .ToList();

    private static List<Entry> Neutral() => Load(Path.Combine(ResourceDir, "Strings.resx"));

    private static int[] Placeholders(string value) =>
        PlaceholderPattern().Matches(value).Select(m => int.Parse(m.Groups[1].Value)).Distinct().Order().ToArray();

    [Fact]
    public void Keys_follow_Area_Element_Purpose_convention()
    {
        var bad = Neutral().Where(e => !KeyPattern().IsMatch(e.Key)).Select(e => e.Key).ToList();
        Assert.True(bad.Count == 0, "Keys must look like Area_Element_Purpose: " + string.Join(", ", bad));
    }

    [Fact]
    public void Keys_are_unique_and_values_not_empty()
    {
        var entries = Neutral();
        var dupes = entries.GroupBy(e => e.Key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dupes.Count == 0, "Duplicate keys: " + string.Join(", ", dupes));

        var empty = entries.Where(e => string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Key).ToList();
        Assert.True(empty.Count == 0, "Empty values: " + string.Join(", ", empty));
    }

    [Fact]
    public void Placeholders_are_contiguous_from_zero()
    {
        var bad = Neutral()
            .Select(e => (e.Key, Indexes: Placeholders(e.Value)))
            .Where(x => x.Indexes.Length > 0 && !x.Indexes.SequenceEqual(Enumerable.Range(0, x.Indexes.Length)))
            .Select(x => $"{x.Key} uses {{{string.Join("},{", x.Indexes)}}}")
            .ToList();
        Assert.True(bad.Count == 0, "Placeholders must be {0},{1},… without gaps: " + string.Join("; ", bad));
    }

    [Fact]
    public void Parameterized_entries_have_a_translator_comment()
    {
        var missing = Neutral()
            .Where(e => Placeholders(e.Value).Length > 0 && string.IsNullOrWhiteSpace(e.Comment))
            .Select(e => e.Key)
            .ToList();
        Assert.True(missing.Count == 0, "Add a <comment> naming each placeholder for: " + string.Join(", ", missing));
    }

    [Fact]
    public void Parameterized_entries_format_with_matching_argument_count()
    {
        foreach (var e in Neutral())
        {
            var count = Placeholders(e.Value).Length;
            var args = Enumerable.Range(0, count).Select(i => (object?)$"arg{i}").ToArray();
            var text = e.Value.Fmt(args);
            Assert.DoesNotContain("{0}", text);
        }
    }

    [Fact]
    public void Every_key_is_used_somewhere()
    {
        var sources = new[] { "src", "tests" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(Root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".axaml"))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.EndsWith("ResourceTests.cs"))
            .Select(File.ReadAllText)
            .ToList();
        var all = string.Join("\n", sources);

        var unused = Neutral()
            .Where(e => !Regex.IsMatch(all, $@"Strings\.{Regex.Escape(e.Key)}\b"))
            .Select(e => e.Key)
            .ToList();
        Assert.True(unused.Count == 0, "Unused resource keys (delete them or use them): " + string.Join(", ", unused));
    }

    [Fact]
    public void Satellite_languages_match_the_neutral_keys_and_placeholders()
    {
        var neutral = Neutral().ToDictionary(e => e.Key, e => Placeholders(e.Value));
        foreach (var file in Directory.EnumerateFiles(ResourceDir, "Strings.*.resx"))
        {
            var translated = Load(file).ToDictionary(e => e.Key, e => Placeholders(e.Value));
            var name = Path.GetFileName(file);

            Assert.True(neutral.Keys.Except(translated.Keys).Count() == 0,
                $"{name} is missing: {string.Join(", ", neutral.Keys.Except(translated.Keys))}");
            Assert.True(translated.Keys.Except(neutral.Keys).Count() == 0,
                $"{name} has unknown keys: {string.Join(", ", translated.Keys.Except(neutral.Keys))}");
            foreach (var (key, indexes) in translated)
                Assert.True(indexes.SequenceEqual(neutral[key]), $"{name}: placeholders differ for {key}");
        }
    }

    [Fact]
    public void No_user_facing_string_mentions_the_named_pipe()
    {
        // How the local engine is reached is an implementation detail. Say "this server" / "the Docker engine".
        var offenders = Neutral()
            .Where(e => Regex.IsMatch(e.Value, @"\bpipes?\b", RegexOptions.IgnoreCase))
            .Select(e => e.Key)
            .ToList();
        Assert.True(offenders.Count == 0, "Strings must not expose the named pipe: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Generated_accessors_return_the_neutral_text()
    {
        Assert.Equal("Containers", Strings.Nav_Containers);
        Assert.Equal("Connected · Docker 29.1", Strings.Status_Connected.Fmt("29.1"));
    }
}
