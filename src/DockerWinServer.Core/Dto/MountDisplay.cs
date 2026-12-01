using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

/// <param name="ReadWrite">False for a read-only mount.</param>
public sealed record MountDisplay(string Source, string Destination, bool ReadWrite, bool IsBind)
{
    public string AccessText => ReadWrite ? Strings.Inspect_ReadWrite : Strings.Inspect_ReadOnly;
}
