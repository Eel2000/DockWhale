using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>A Compose project (or "Standalone") with its containers.</summary>
public sealed class ContainerGroup(string name, bool isStandalone, IEnumerable<ContainerRow> rows)
{
    public string Name { get; } = name;
    public bool IsStandalone { get; } = isStandalone;
    public ObservableCollection<ContainerRow> Rows { get; } = new(rows);
    public string CountText => Strings.Group_Count.Fmt(Rows.Count);
}
