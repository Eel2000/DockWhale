using System.Globalization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static class PullErrors
{
    /// <summary>A short, plain-words reason for a failed pull, based on what the registry or engine said.</summary>
    public static string Describe(string? raw)
    {
        var text = raw ?? "";
        bool Has(string s) => text.Contains(s, StringComparison.OrdinalIgnoreCase);

        if (WindowsVersionErrors.TryDescribe(text) is { } windows) return windows;
        if (Has("manifest unknown") || Has("not found") || Has("no such image") || Has("repository does not exist"))
            return Strings.Pull_Err_NotFound;
        if (Has("denied") || Has("unauthorized") || Has("authentication required") || Has("requires authentication"))
            return Strings.Pull_Err_Denied;
        if (Has("no matching manifest") || Has("no matching platform"))
            return Strings.Pull_Err_Platform;
        if (Has("no such host") || Has("timeout") || Has("timed out") || Has("connection refused") || Has("dial tcp") || Has("tls"))
            return Strings.Pull_Err_Offline;
        return UserText.Sanitize(text.Length > 0 ? text : Strings.Pull_Err_Unknown);
    }
}
