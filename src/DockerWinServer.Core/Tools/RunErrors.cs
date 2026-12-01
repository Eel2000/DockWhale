using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static class RunErrors
{
    /// <summary>A plain-words reason for a failed create or start, from what the engine said.</summary>
    public static string Describe(string? raw)
    {
        var text = raw ?? "";
        bool Has(string s) => text.Contains(s, StringComparison.OrdinalIgnoreCase);

        if (WindowsVersionErrors.TryDescribe(text) is { } windows) return windows;
        if (Has("No such image") || Has("pull access denied") || Has("not found: manifest"))
            return Strings.Run_Err_NoImage;
        if (Has("is already in use") && Has("name")) return Strings.Run_Err_NameTaken;
        if (Has("port is already allocated") || Has("address already in use") || Has("only one usage of each socket"))
            return Strings.Run_Err_PortBusy;
        if (Has("isolation")) return Strings.Run_Err_Isolation;
        return UserText.Sanitize(text.Length > 0 ? text : Strings.Pull_Err_Unknown);
    }
}
