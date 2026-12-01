using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

public enum RestartMode { No, Always, UnlessStopped, OnFailure }
