using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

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
