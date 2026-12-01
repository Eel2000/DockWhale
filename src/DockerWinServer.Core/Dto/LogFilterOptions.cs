using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

public sealed record LogFilterOptions(string Search, bool ErrorsOnly, DateTime? SinceUtc, IReadOnlySet<string>? Containers);
