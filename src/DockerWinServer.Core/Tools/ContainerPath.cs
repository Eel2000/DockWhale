using System.Formats.Tar;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

/// <summary>Windows path handling for paths inside a container (always backslashes, always a drive root).</summary>
public static partial class ContainerPath
{
    [GeneratedRegex(@"^[A-Za-z]:\\?$")]
    private static partial Regex DriveRoot();

    public static string Normalize(string path)
    {
        var p = path.Trim().Replace('/', '\\');
        return DriveRoot().IsMatch(p) ? p[..2] + "\\" : p;
    }

    public static bool IsRoot(string path) => DriveRoot().IsMatch(Normalize(path));

    public static string Combine(string directory, string name)
    {
        var dir = Normalize(directory);
        return dir.EndsWith('\\') ? dir + name : dir + "\\" + name;
    }

    public static string Parent(string path)
    {
        var p = Normalize(path).TrimEnd('\\');
        if (p.Length <= 2) return Normalize(p);              // "C:" -> "C:\"
        var slash = p.LastIndexOf('\\');
        return slash <= 2 ? p[..2] + "\\" : p[..slash];       // "C:\app" -> "C:\", "C:\app\x" -> "C:\app"
    }
}
