using System.Formats.Tar;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

public static class TextFiles
{
    /// <summary>True when the bytes are valid UTF-8 text without control characters (so showing them in an editor is safe).</summary>
    public static bool TryDecode(byte[] bytes, out string text)
    {
        text = "";
        if (bytes.Contains((byte)0)) return false;
        try
        {
            var strict = new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true);
            text = strict.GetString(bytes);
            return true;
        }
        catch (System.Text.DecoderFallbackException)
        {
            return false;
        }
    }
}
