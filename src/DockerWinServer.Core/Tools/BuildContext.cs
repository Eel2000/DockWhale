using System.Formats.Tar;
using System.Text;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

public static class BuildContext
{
    /// <summary>
    /// Packs a folder into the tar stream the engine's build call expects, leaving out what .dockerignore excludes.
    /// The tar is written to a temporary file (a context can be large) that is deleted when the stream is closed.
    /// </summary>
    public static FileStream CreateTar(string folder, out int fileCount)
    {
        var root = Path.GetFullPath(folder);
        var ignore = new DockerIgnore(File.Exists(Path.Combine(root, ".dockerignore"))
            ? File.ReadAllText(Path.Combine(root, ".dockerignore")) : null);

        var temp = new FileStream(Path.Combine(Path.GetTempPath(), $"dws-build-{Guid.NewGuid():N}.tar"),
            FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        var count = 0;
        using (var writer = new TarWriter(temp, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                // The Dockerfile and .dockerignore always go in: the engine needs them even when listed.
                var always = relative.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase) || relative == ".dockerignore";
                if (!always && ignore.IsIgnored(relative)) continue;
                writer.WriteEntry(file, relative);
                count++;
            }
        }
        temp.Position = 0;
        fileCount = count;
        return temp;
    }
}
