using System.Xml.Linq;

namespace DockerWinServer.Tests;

public sealed class ManifestTests
{
    private static string AppFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
                return Path.Combine(dir.FullName, "src", "DockerWinServer.App");
        throw new InvalidOperationException("Repository root not found.");
    }

    private static string Level(string manifest)
    {
        XNamespace asm = "urn:schemas-microsoft-com:asm.v3";
        var doc = XDocument.Load(Path.Combine(AppFolder(), manifest));
        return doc.Descendants(asm + "requestedExecutionLevel").Single().Attribute("level")!.Value;
    }

    [Fact]
    public void The_release_app_asks_for_administrator_rights_when_it_starts()
        => Assert.Equal("requireAdministrator", Level("app.manifest"));

    [Fact]
    public void Debug_builds_do_not_so_dotnet_run_works_from_a_normal_terminal()
        => Assert.Equal("asInvoker", Level("app.debug.manifest"));

    [Fact]
    public void The_project_uses_the_debug_manifest_only_for_debug_builds()
    {
        var project = File.ReadAllText(Path.Combine(AppFolder(), "DockerWinServer.App.csproj"));

        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", project);
        Assert.Contains("Condition=\"'$(Configuration)' == 'Debug'\">app.debug.manifest</ApplicationManifest>", project);
    }
}
