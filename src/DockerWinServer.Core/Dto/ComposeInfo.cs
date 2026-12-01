using System.Runtime.Versioning;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

public sealed record ComposeInfo(bool Available, string? Version, string? Detail)
{
    public static ComposeInfo Missing(string detail) => new(false, null, detail);
}
