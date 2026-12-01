using DockerWinServer.Core.Resources;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

/// <summary>
/// Keeps technical connection details out of text shown to users. The local engine is reached through a
/// Windows named pipe; users should only ever see "this server" / "the local Docker engine".
/// </summary>
public static partial class UserText
{
    // Matches every spelling of a named-pipe path: npipe:////./pipe/x, npipe://./pipe/x, //./pipe/x, \\.\pipe\x
    [GeneratedRegex(@"(?:npipe:)?[/\\]{2,4}\.[/\\]pipe[/\\][\w.\-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PipePattern();

    /// <summary>Replaces any named-pipe path in <paramref name="text"/> with a plain-language phrase.</summary>
    public static string Sanitize(string? text)
        => string.IsNullOrEmpty(text) ? "" : PipePattern().Replace(text, Strings.Connection_LocalEngine);

    /// <summary>True when the endpoint is the local engine (a named pipe) rather than a remote address.</summary>
    public static bool IsLocalEndpoint(string endpoint)
        => endpoint.StartsWith("npipe:", StringComparison.OrdinalIgnoreCase);

    /// <summary>"this server" for the local engine, otherwise the remote address itself.</summary>
    public static string DescribeEndpoint(string endpoint)
        => IsLocalEndpoint(endpoint) ? Strings.Connection_ThisServer : endpoint;
}
