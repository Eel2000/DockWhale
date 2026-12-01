using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Tools;

public static partial class RegistryNames
{
    public const string DockerHub = "docker.io";

    /// <summary>The address Docker Hub logins use in the engine's auth config.</summary>
    public const string DockerHubAuthAddress = "https://index.docker.io/v1/";

    /// <summary>Which registry an image lives in: its first path part when that looks like a host, otherwise Docker Hub.</summary>
    public static string ServerFor(string repository)
    {
        var slash = repository.IndexOf('/');
        if (slash > 0)
        {
            var first = repository[..slash];
            if (first.Contains('.') || first.Contains(':') || first == "localhost") return Normalize(first);
        }
        return DockerHub;
    }

    /// <summary>One spelling per registry: no scheme, no trailing slash, lower case; Docker Hub's many names collapse to docker.io.</summary>
    public static string Normalize(string server)
    {
        var s = server.Trim().ToLowerInvariant();
        s = SchemePrefix().Replace(s, "").TrimEnd('/');
        if (s.EndsWith("/v1", StringComparison.Ordinal) || s.EndsWith("/v2", StringComparison.Ordinal)) s = s[..^3];
        return s is "" or "docker.io" or "index.docker.io" or "registry-1.docker.io" or "hub.docker.com" ? DockerHub : s;
    }

    /// <summary>"Docker Hub" for docker.io, otherwise the host name.</summary>
    public static string Display(string server) => server == DockerHub ? Resources.Strings.Registry_DockerHub : server;

    [GeneratedRegex("^https?://")]
    private static partial Regex SchemePrefix();
}
