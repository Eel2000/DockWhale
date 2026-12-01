using System.IO.Compression;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

public sealed record InstallResult(bool Success, bool RebootRequired, string Message);
