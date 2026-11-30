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

/// <summary>The Volumes screen: named volumes and bind mounts, who uses them, create, delete and prune.</summary>
public sealed partial class VolumesViewModel : ViewModelBase
{
    private enum Pending { None, Delete, Prune }

    private readonly DockerService _docker;
    private readonly Func<IReadOnlyList<ContainerItem>> _containers;
    private readonly Func<Func<Task>, Task> _run;
    private IReadOnlyList<VolumeItem> _all = [];
    private string _search = "";
    private Pending _pending;

    /// <param name="containers">Current containers: they tell us which volumes are in use and which folders are bind-mounted.</param>
    /// <param name="run">Runs work with the app's shared busy indicator and error banner.</param>
    public VolumesViewModel(DockerService docker, Func<IReadOnlyList<ContainerItem>> containers, Func<Func<Task>, Task> run)
    {
        _docker = docker;
        _containers = containers;
        _run = run;
    }

    public ObservableCollection<VolumeItem> Items { get; } = [];

    [ObservableProperty] public partial string AllChipText { get; set; } = Strings.Filter_VolAll.Fmt(0);
    [ObservableProperty] public partial string VolumesChipText { get; set; } = Strings.Filter_VolVolumes.Fmt(0);
    [ObservableProperty] public partial string BindsChipText { get; set; } = Strings.Filter_VolBinds.Fmt(0);
    [ObservableProperty] public partial string UnusedChipText { get; set; } = Strings.Filter_VolUnused.Fmt(0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterVolumes), nameof(IsFilterBinds), nameof(IsFilterUnused))]
    public partial VolumeFilterKind Filter { get; set; } = VolumeFilterKind.All;

    public bool IsFilterAll => Filter == VolumeFilterKind.All;
    public bool IsFilterVolumes => Filter == VolumeFilterKind.Volumes;
    public bool IsFilterBinds => Filter == VolumeFilterKind.Binds;
    public bool IsFilterUnused => Filter == VolumeFilterKind.Unused;

    [ObservableProperty] public partial bool HasNone { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectedIsBind), nameof(SelectedIsUnused), nameof(SelectedInUse),
        nameof(SelectedName), nameof(SelectedLocation), nameof(SelectedSizeText), nameof(SelectedUsedByText))]
    [NotifyCanExecuteChangedFor(nameof(AskDeleteCommand))]
    public partial VolumeItem? Selected { get; set; }

    // Never null, so the (hidden when nothing is selected) detail panel doesn't bind through a null value.
    public string SelectedName => Selected?.Name ?? "";
    public string SelectedLocation => Selected?.Location ?? "";
    public string SelectedSizeText => Selected?.SizeText ?? "";
    public string SelectedUsedByText => Selected?.UsedByText ?? "";

    public bool HasSelection => Selected is not null;
    public bool SelectedIsBind => Selected is { IsBind: true };
    public bool SelectedIsUnused => Selected is { IsUnused: true };
    public bool SelectedInUse => Selected is { IsBind: false, IsUnused: false };

    // Create form
    [ObservableProperty] public partial bool ShowCreate { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string NewName { get; set; } = "";

    // Confirmation bar (delete one volume / prune all unused)
    [ObservableProperty] public partial bool ShowConfirm { get; set; }
    [ObservableProperty] public partial string ConfirmText { get; set; } = "";

    partial void OnFilterChanged(VolumeFilterKind value) => Rebuild();

    public void ApplySearch(string term)
    {
        _search = term?.Trim() ?? "";
        Rebuild();
    }

    public async Task LoadAsync()
    {
        _all = await _docker.ListVolumesAsync(_containers());
        Rebuild();
    }

    public void Clear()
    {
        _all = [];
        Rebuild();
    }

    private void Rebuild()
    {
        AllChipText = Strings.Filter_VolAll.Fmt(_all.Count);
        VolumesChipText = Strings.Filter_VolVolumes.Fmt(_all.Count(v => !v.IsBind));
        BindsChipText = Strings.Filter_VolBinds.Fmt(_all.Count(v => v.IsBind));
        UnusedChipText = Strings.Filter_VolUnused.Fmt(_all.Count(v => v.IsUnused));

        var visible = _all.Where(v => Filter switch
            {
                VolumeFilterKind.Volumes => !v.IsBind,
                VolumeFilterKind.Binds => v.IsBind,
                VolumeFilterKind.Unused => v.IsUnused,
                _ => true,
            })
            .Where(v => _search.Length == 0
                        || v.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)
                        || v.UsedBy.Contains(_search, StringComparison.OrdinalIgnoreCase)
                        || v.Location.Contains(_search, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var selectedName = Selected?.Name;
        Items.Clear();
        foreach (var v in visible) Items.Add(v);
        Selected = Items.FirstOrDefault(v => v.Name == selectedName);
        HasNone = Items.Count == 0;
        AskPruneCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void SetFilter(VolumeFilterKind kind) => Filter = kind;

    [RelayCommand]
    private Task RefreshAsync() => _run(LoadAsync);

    [RelayCommand]
    private void ToggleCreate()
    {
        ShowCreate = !ShowCreate;
        NewName = "";
    }

    private bool CanCreate() => !string.IsNullOrWhiteSpace(NewName);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => _run(async () =>
    {
        await _docker.CreateVolumeAsync(NewName.Trim());
        ShowCreate = false;
        NewName = "";
        await LoadAsync();
    });

    private bool CanDelete() => Selected is { IsUnused: true };

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void AskDelete()
    {
        _pending = Pending.Delete;
        ConfirmText = Strings.Volumes_ConfirmDelete.Fmt(Selected?.Name);
        ShowConfirm = true;
    }

    private bool CanPrune() => _all.Any(v => v.IsUnused);

    [RelayCommand(CanExecute = nameof(CanPrune))]
    private void AskPrune()
    {
        _pending = Pending.Prune;
        ConfirmText = Strings.Volumes_ConfirmPrune;
        ShowConfirm = true;
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        _pending = Pending.None;
        ShowConfirm = false;
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        var action = _pending;
        var name = Selected?.Name;
        CancelConfirm();

        await _run(async () =>
        {
            if (action == Pending.Delete && name is not null) await _docker.RemoveVolumeAsync(name);
            else if (action == Pending.Prune) await _docker.PruneVolumesAsync();
            await LoadAsync();
        });
    }
}
