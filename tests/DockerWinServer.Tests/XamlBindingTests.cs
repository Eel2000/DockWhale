using System.Text.RegularExpressions;

namespace DockerWinServer.Tests;

/// <summary>
/// Hidden panels are still bound, so a binding that walks through a property which is null until something is
/// selected or connected logs "Value is null" binding errors at runtime. Views must bind to non-null view-model
/// properties instead (for example <c>Volumes.SelectedName</c>, not <c>Volumes.Selected.Name</c>).
/// </summary>
public sealed partial class XamlBindingTests
{
    // View-model properties that are null until the user selects something or the app connects.
    private static readonly HashSet<string> NullableUntilSet = ["Engine", "Selected", "SelectedImage", "SelectedContainer", "SelectedStack", "Info"];

    [GeneratedRegex(@"\{Binding\s+(?<path>[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+)")]
    private static partial Regex BindingPath();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DockerWinServer.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void No_binding_passes_through_a_property_that_can_be_null()
    {
        var views = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "DockerWinServer.App", "Views"), "*.axaml");
        var offenders = new List<string>();

        foreach (var file in views)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match m in BindingPath().Matches(lines[i]))
                {
                    var segments = m.Groups["path"].Value.Split('.');
                    // Only the LAST segment may be nullable (it is then the bound value itself, e.g. SelectedItem).
                    if (segments[..^1].Any(NullableUntilSet.Contains))
                        offenders.Add($"{Path.GetFileName(file)}:{i + 1}  {m.Groups["path"].Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Bind to a non-null view-model property instead of walking through a nullable one:\n" + string.Join("\n", offenders));
    }

    [Theory]
    [InlineData("Volumes.Selected.Name", true)]
    [InlineData("Engine.Version", true)]
    [InlineData("Volumes.SelectedName", false)]
    [InlineData("Volumes.Selected", false)]   // the bound value itself: fine for SelectedItem
    [InlineData("Compose.Stacks", false)]
    public void The_rule_flags_the_paths_that_caused_the_runtime_errors(string path, bool shouldFlag)
    {
        var flagged = path.Split('.')[..^1].Any(NullableUntilSet.Contains);
        Assert.Equal(shouldFlag, flagged);
    }
}
