using System.Globalization;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

/// <summary>A row of the per-container event table: what happened and a plain-words detail.</summary>
public sealed record ContainerEventRow(HostEvent Event, string Detail);
