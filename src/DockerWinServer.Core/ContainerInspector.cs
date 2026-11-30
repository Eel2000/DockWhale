using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

public sealed record EnvVariable(string Name, string Value, bool IsSecret);

/// <param name="ReadWrite">False for a read-only mount.</param>
public sealed record MountDisplay(string Source, string Destination, bool ReadWrite, bool IsBind)
{
    public string AccessText => ReadWrite ? Strings.Inspect_ReadWrite : Strings.Inspect_ReadOnly;
}

/// <summary>What the Inspect tab shows about a container, flattened from the engine's inspect response.</summary>
public sealed record ContainerInfo(
    string Id,
    string Name,
    string Image,
    string Isolation,
    string CredentialSpec,
    string RestartPolicy,
    string Network,
    DateTime CreatedUtc,
    string WorkingDir,
    string State,
    int ExitCode,
    int RestartCount,
    DateTime? StartedUtc,
    string Health,
    IReadOnlyList<MountDisplay> Mounts,
    IReadOnlyList<EnvVariable> Env)
{
    public bool HasCredentialSpec => CredentialSpec.Length > 0;
    public string CredentialSpecText => HasCredentialSpec ? CredentialSpec : Strings.Inspect_NoCredentialSpec;
    public string IsolationText => WindowsBuild.NormalizeIsolation(Isolation, "") switch
    {
        "process" => Strings.Isolation_Process,
        "hyperv" => Strings.Isolation_HyperV,
        _ => Strings.Common_NotAvailable,
    };
    public string CreatedText => FriendlyTime.Describe(CreatedUtc, DateTime.Now);
    public bool HasHealthCheck => Health.Length > 0;
    public bool IsRestarting => string.Equals(State, "restarting", StringComparison.OrdinalIgnoreCase);
}

public static partial class FriendlyTime
{
    /// <summary>"13:41" for today, "Yesterday 13:41", or "24 Nov 13:41".</summary>
    public static string Describe(DateTime utc, DateTime now)
    {
        var local = utc.ToLocalTime();
        var clock = local.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (local.Date == now.Date) return clock;
        if (local.Date == now.Date.AddDays(-1)) return $"{Strings.Time_Yesterday} {clock}";
        return $"{local.ToString("d MMM", CultureInfo.CurrentCulture)} {clock}";
    }
}

public static partial class ContainerInspector
{
    public const string MaskedValue = "••••••••";

    [GeneratedRegex(@"(?i)pass(word|wd)?|pwd|secret|token|api[_-]?key|private[_-]?key|access[_-]?key|connection[_-]?string|credential|\bkey\b|_key$")]
    private static partial Regex SecretName();

    /// <summary>Environment variable names that look like secrets: their values stay hidden until the user clicks Reveal.</summary>
    public static bool IsSecretName(string name) => SecretName().IsMatch(name);

    public static string RestartPolicyText(string? kind, long maxRetries)
    {
        var key = new string((kind ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "always" => Strings.Restart_Always,
            "unlessstopped" => Strings.Restart_UnlessStopped,
            "onfailure" => maxRetries > 0 ? Strings.Restart_OnFailureMax.Fmt(maxRetries) : Strings.Restart_OnFailure,
            _ => Strings.Restart_No,
        };
    }

    /// <summary>The gMSA credential spec attached through a "credentialspec=..." security option, or empty.</summary>
    public static string CredentialSpecFrom(IEnumerable<string>? securityOptions)
    {
        const string prefix = "credentialspec=";
        var opt = securityOptions?.FirstOrDefault(o => o.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return opt is null ? "" : opt[prefix.Length..];
    }

    public static EnvVariable ParseEnv(string entry)
    {
        var eq = entry.IndexOf('=');
        var name = eq < 0 ? entry : entry[..eq];
        var value = eq < 0 ? "" : entry[(eq + 1)..];
        return new EnvVariable(name, value, IsSecretName(name));
    }

    public static ContainerInfo From(ContainerInspectResponse r)
    {
        var network = r.NetworkSettings?.Networks?.FirstOrDefault();
        var networkText = network is { } n ? $"{n.Key}, {n.Value.IPAddress}".TrimEnd(',', ' ') : "";

        DateTime? started = DateTime.TryParse(r.State?.StartedAt, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var s) && s.Year > 1 ? s : null;

        return new ContainerInfo(
            r.ID ?? "",
            (r.Name ?? "").TrimStart('/'),
            r.Config?.Image ?? r.Image ?? "",
            r.HostConfig?.Isolation ?? "",
            CredentialSpecFrom(r.HostConfig?.SecurityOpt),
            RestartPolicyText(r.HostConfig?.RestartPolicy?.Name.ToString(), r.HostConfig?.RestartPolicy?.MaximumRetryCount ?? 0),
            networkText,
            r.Created.ToUniversalTime(),
            r.Config?.WorkingDir ?? "",
            r.State?.Status ?? "",
            (int)(r.State?.ExitCode ?? 0),
            (int)r.RestartCount,
            started,
            r.State?.Health?.Status ?? "",
            (r.Mounts ?? []).Select(m => new MountDisplay(m.Source ?? "", m.Destination ?? "", m.RW, m.Type == "bind")).ToList(),
            (r.Config?.Env ?? []).Select(ParseEnv).ToList());
    }

    private static readonly JsonSerializerOptions RawOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // This JSON is read by people, not embedded in a web page: show "+" and "•" as themselves instead of + / •.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// The engine's inspect data as indented JSON with Docker's own field names. Secret-looking environment values are
    /// masked, so copying the JSON into a ticket or chat does not leak them.
    /// </summary>
    public static string ToRawJson(ContainerInspectResponse response)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(response, RawOptions))!;
        if (node["Config"]?["Env"] is JsonArray env)
        {
            for (var i = 0; i < env.Count; i++)
            {
                if (env[i]?.GetValue<string>() is not { } entry) continue;
                var parsed = ParseEnv(entry);
                if (parsed.IsSecret) env[i] = $"{parsed.Name}={MaskedValue}";
            }
        }
        return node.ToJsonString(RawOptions);
    }
}
