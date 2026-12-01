using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

/// <summary>One banner above the container table: a restarting loop or a container that can't start.</summary>
public sealed record AlertItem(bool IsBad, string Message, string Detail, string ActionText, int TargetTab)
{
    public bool IsWarn => !IsBad;
    public bool HasDetail => Detail.Length > 0;
    public bool HasAction => ActionText.Length > 0;
}
