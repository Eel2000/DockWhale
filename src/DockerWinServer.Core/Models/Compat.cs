using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Models;

/// <summary>How a container's image compares with its host, as shown in the "Image vs host" column.</summary>
public enum Compat { Unknown, Matches, HyperV, Mismatch }
