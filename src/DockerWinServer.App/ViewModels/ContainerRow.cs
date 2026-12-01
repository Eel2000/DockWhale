using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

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
