using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

/// <summary>A signed-in registry as shown in the list.</summary>
public sealed record RegistryRow(string Server, string Username)
{
    public string Title => Strings.Registry_AsUser.Fmt(RegistryNames.Display(Server), Username);
}
