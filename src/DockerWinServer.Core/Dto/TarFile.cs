using System.Formats.Tar;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Dto;

public sealed record TarFile(string Name, byte[]? Content, bool TooLarge);
