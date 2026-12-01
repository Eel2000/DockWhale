using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

/// <summary>Sidebar page indices. They must match the order of the items in the sidebar list in MainWindow.axaml.</summary>
public static class Pages
{
    public const int Containers = 0;
    public const int Images = 1;
    public const int Volumes = 2;
    public const int Networks = 3;
    public const int Logs = 4;
    public const int Stacks = 5;
    public const int Health = 6;
    public const int Settings = 7;
}
