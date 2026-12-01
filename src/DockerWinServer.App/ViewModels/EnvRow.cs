using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>An environment variable row. Secret-looking values stay masked until the user reveals them.</summary>
public sealed partial class EnvRow(EnvVariable variable) : ObservableObject
{
    public string Name { get; } = variable.Name;
    public bool IsSecret { get; } = variable.IsSecret;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayValue), nameof(ButtonText))]
    public partial bool IsRevealed { get; set; }

    public string DisplayValue => IsSecret && !IsRevealed ? ContainerInspector.MaskedValue : variable.Value;
    public string ButtonText => IsRevealed ? Strings.Inspect_Hide : Strings.Inspect_Reveal;

    [RelayCommand]
    private void Toggle() => IsRevealed = !IsRevealed;
}
