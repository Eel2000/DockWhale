using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

/// <summary>A folder or named volume mounted into the container.</summary>
public sealed record VolumeMapping(string Source, string Target, bool ReadOnly)
{
    /// <summary>The "source:target[:ro]" form the engine's Binds list uses.</summary>
    public string Bind => ReadOnly ? $"{Source}:{Target}:ro" : $"{Source}:{Target}";
}
