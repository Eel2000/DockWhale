using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>The Networks screen: the host's Docker networks and a guided way to create a NAT, transparent or L2 bridge one.</summary>
public sealed partial class NetworksViewModel : ViewModelBase
{
    // Windows network drivers the "Create a network" panel offers, in the order of its radio buttons.
    private static readonly string[] Drivers = ["nat", "transparent", "l2bridge"];

    private readonly DockerService _docker;
    private readonly Func<Func<Task>, Task> _run;
    private IReadOnlyList<NetworkItem> _all = [];
    private string _search = "";

    /// <param name="run">Runs work with the app's shared busy indicator and error banner.</param>
    public NetworksViewModel(DockerService docker, Func<Func<Task>, Task> run)
    {
        _docker = docker;
        _run = run;
    }

    public ObservableCollection<NetworkItem> Items { get; } = [];

    [ObservableProperty] public partial string AllChipText { get; set; } = Strings.Filter_NetAll.Fmt(0);
    [ObservableProperty] public partial string NatChipText { get; set; } = Strings.Filter_NetNat.Fmt(0);
    [ObservableProperty] public partial string TransparentChipText { get; set; } = Strings.Filter_NetTransparent.Fmt(0);
    [ObservableProperty] public partial string L2ChipText { get; set; } = Strings.Filter_NetL2.Fmt(0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterNat), nameof(IsFilterTransparent), nameof(IsFilterL2))]
    public partial NetworkFilterKind Filter { get; set; } = NetworkFilterKind.All;

    public bool IsFilterAll => Filter == NetworkFilterKind.All;
    public bool IsFilterNat => Filter == NetworkFilterKind.Nat;
    public bool IsFilterTransparent => Filter == NetworkFilterKind.Transparent;
    public bool IsFilterL2 => Filter == NetworkFilterKind.L2Bridge;

    [ObservableProperty] public partial bool HasNone { get; set; } = true;

    // Create panel
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string NewName { get; set; } = "";

    /// <summary>0 = NAT, 1 = Transparent, 2 = L2 bridge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModeNat), nameof(IsModeTransparent), nameof(IsModeL2))]
    public partial int ModeIndex { get; set; }

    public bool IsModeNat { get => ModeIndex == 0; set { if (value) ModeIndex = 0; } }
    public bool IsModeTransparent { get => ModeIndex == 1; set { if (value) ModeIndex = 1; } }
    public bool IsModeL2 { get => ModeIndex == 2; set { if (value) ModeIndex = 2; } }

    /// <summary>Overlay needs Swarm; say whether that is the reason it is unavailable.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlayNote))]
    public partial bool SwarmActive { get; set; }

    public string OverlayNote => SwarmActive ? Strings.Network_Overlay_Swarm : Strings.Network_Overlay_NoSwarm;

    partial void OnFilterChanged(NetworkFilterKind value) => Rebuild();

    public void ApplySearch(string term)
    {
        _search = term?.Trim() ?? "";
        Rebuild();
    }

    public async Task LoadAsync()
    {
        _all = await _docker.ListNetworksAsync();
        Rebuild();
    }

    public void Clear()
    {
        _all = [];
        Rebuild();
    }

    private void Rebuild()
    {
        AllChipText = Strings.Filter_NetAll.Fmt(_all.Count);
        NatChipText = Strings.Filter_NetNat.Fmt(_all.Count(n => n.IsNat));
        TransparentChipText = Strings.Filter_NetTransparent.Fmt(_all.Count(n => n.IsTransparent));
        L2ChipText = Strings.Filter_NetL2.Fmt(_all.Count(n => n.IsL2Bridge));

        var visible = _all.Where(n => Filter switch
            {
                NetworkFilterKind.Nat => n.IsNat,
                NetworkFilterKind.Transparent => n.IsTransparent,
                NetworkFilterKind.L2Bridge => n.IsL2Bridge,
                _ => true,
            })
            .Where(n => _search.Length == 0
                        || n.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)
                        || n.Subnet.Contains(_search, StringComparison.OrdinalIgnoreCase)
                        || n.ModeText.Contains(_search, StringComparison.OrdinalIgnoreCase));

        Items.Clear();
        foreach (var n in visible) Items.Add(n);
        HasNone = Items.Count == 0;
    }

    [RelayCommand]
    private void SetFilter(NetworkFilterKind kind) => Filter = kind;

    [RelayCommand]
    private Task RefreshAsync() => _run(LoadAsync);

    private bool CanCreate() => !string.IsNullOrWhiteSpace(NewName);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => _run(async () =>
    {
        await _docker.CreateNetworkAsync(NewName.Trim(), Drivers[Math.Clamp(ModeIndex, 0, Drivers.Length - 1)]);
        NewName = "";
        ModeIndex = 0;
        await LoadAsync();
    });

    [RelayCommand]
    private void CancelCreate()
    {
        NewName = "";
        ModeIndex = 0;
    }
}
