using System.Formats.Tar;

namespace DockerWinServer.Tests;

public sealed class BuildContextTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dws-ctx-{Guid.NewGuid():N}");

    public BuildContextTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string relative, string content = "x")
    {
        var path = Path.Combine(_dir, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static List<string> Names(Stream tar)
    {
        var names = new List<string>();
        using var reader = new TarReader(tar, leaveOpen: true);
        while (reader.GetNextEntry() is { } entry) names.Add(entry.Name);
        return names;
    }

    [Fact]
    public void The_folder_is_packed_with_forward_slash_paths()
    {
        Write("Dockerfile", "FROM scratch");
        Write("src/app.txt");

        using var tar = BuildContext.CreateTar(_dir, out var count);

        Assert.Equal(2, count);
        Assert.Equal(["Dockerfile", "src/app.txt"], Names(tar).Order().ToList());
    }

    [Fact]
    public void Files_listed_in_dockerignore_are_left_out_but_the_dockerfile_always_goes_in()
    {
        Write("Dockerfile", "FROM scratch");
        Write(".dockerignore", "bin\nDockerfile\n*.log");
        Write("bin/app.dll");
        Write("run.log");
        Write("keep.txt");

        using var tar = BuildContext.CreateTar(_dir, out _);
        var names = Names(tar);

        Assert.Contains("Dockerfile", names);
        Assert.Contains("keep.txt", names);
        Assert.DoesNotContain("bin/app.dll", names);
        Assert.DoesNotContain("run.log", names);
    }

    [Fact]
    public void The_temporary_tar_is_deleted_when_the_stream_is_closed()
    {
        Write("Dockerfile");
        var tar = BuildContext.CreateTar(_dir, out _);
        var path = tar.Name;
        Assert.True(File.Exists(path));

        tar.Dispose();

        Assert.False(File.Exists(path));
    }
}
