using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

/// <summary>One command and what it printed, as shown in the transcript.</summary>
public sealed record TranscriptEntry(string Prompt, string Command, string Output, string ExitText, bool Failed)
{
    public bool HasOutput => Output.Length > 0;
    public bool HasExitText => ExitText.Length > 0;
}
