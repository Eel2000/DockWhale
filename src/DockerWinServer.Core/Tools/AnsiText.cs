using System.Formats.Tar;
using System.Text;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

/// <summary>Plain-text shell output: removes the colour and cursor codes a terminal program writes.</summary>
public static partial class AnsiText
{
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B[@-Z\\-_]")]
    private static partial Regex Escapes();

    public static string Strip(string text) => Escapes().Replace(text, "").Replace("\r\n", "\n").Replace("\r", "");
}
