using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

public sealed record RestartLoopInfo(string Container, int Count, int Minutes);
