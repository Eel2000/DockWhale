using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

public enum ContainerFilterKind { All, Running, Stopped, Attention }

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

/// <summary>One banner above the container table: a restarting loop or a container that can't start.</summary>
public sealed record AlertItem(bool IsBad, string Message, string Detail, string ActionText, int TargetTab)
{
    public bool IsWarn => !IsBad;
    public bool HasDetail => Detail.Length > 0;
    public bool HasAction => ActionText.Length > 0;
}

/// <summary>A container row with a checkbox. Selection changes are reported so the toolbar can enable itself.</summary>
public sealed partial class ContainerRow : ObservableObject
{
    private readonly Action _selectionChanged;
    private readonly bool _ready;

    public ContainerRow(ContainerItem item, bool selected, Action selectionChanged)
    {
        Item = item;
        _selectionChanged = selectionChanged;
        IsSelected = selected;
        _ready = true; // from here on, user toggles are reported (restoring the initial selection is not)
    }

    public ContainerItem Item { get; }

    [ObservableProperty] public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (_ready) _selectionChanged();
    }
}

/// <summary>A Compose project (or "Standalone") with its containers.</summary>
public sealed class ContainerGroup(string name, bool isStandalone, IEnumerable<ContainerRow> rows)
{
    public string Name { get; } = name;
    public bool IsStandalone { get; } = isStandalone;
    public ObservableCollection<ContainerRow> Rows { get; } = new(rows);
    public string CountText => Strings.Group_Count.Fmt(Rows.Count);
}
