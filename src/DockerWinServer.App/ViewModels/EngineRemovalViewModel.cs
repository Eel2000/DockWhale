using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>
/// Settings → Docker Engine: remove the engine DockWhale installed. The button only appears for that engine, a confirmation
/// comes first, and deleting the engine's data is a separate, unticked choice.
/// </summary>
public sealed partial class EngineRemovalViewModel(
    Func<Task<bool>> canRemove,
    Func<bool, IProgress<SetupProgress>, CancellationToken, Task<RemovalResult>> remove,
    Func<Task> afterRemoved) : ViewModelBase
{
    private CancellationTokenSource? _cts;

    /// <summary>True when the Docker service on this machine is the one DockWhale installed.</summary>
    [ObservableProperty] public partial bool CanRemove { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowButton))]
    public partial bool IsConfirming { get; set; }

    [ObservableProperty] public partial bool DeleteData { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowButton), nameof(CanEdit))]
    public partial bool IsRemoving { get; set; }

    public bool CanEdit => !IsRemoving;
    public bool ShowButton => CanRemove && !IsConfirming && !IsRemoving;

    partial void OnCanRemoveChanged(bool value) => OnPropertyChanged(nameof(ShowButton));

    [ObservableProperty] public partial string ProgressText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(ResultShowsBad), nameof(ResultShowsGood))]
    public partial string ResultText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultShowsBad), nameof(ResultShowsGood))]
    public partial bool ResultIsBad { get; set; }

    public bool HasResult => ResultText.Length > 0;
    public bool ResultShowsBad => HasResult && ResultIsBad;
    public bool ResultShowsGood => HasResult && !ResultIsBad;

    /// <summary>Looks at this machine again (when Settings opens, and after the engine was installed or removed).</summary>
    public async Task RefreshAsync()
    {
        if (IsRemoving) return;
        try { CanRemove = await canRemove(); }
        catch { CanRemove = false; }   // when in doubt the button stays hidden
        if (!CanRemove) IsConfirming = false;
    }

    [RelayCommand]
    private void Ask()
    {
        if (!CanRemove || IsRemoving) return;
        DeleteData = false;
        ResultText = "";
        IsConfirming = true;
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsRemoving) _cts?.Cancel();
        else IsConfirming = false;
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (!CanRemove || IsRemoving) return;

        using var cts = _cts = new CancellationTokenSource();
        IsRemoving = true;
        ResultText = "";
        ProgressText = "";
        var progress = new Progress<SetupProgress>(p => ProgressText = p.Message);   // reports back on the UI thread
        try
        {
            var result = await remove(DeleteData, progress, cts.Token);
            ResultIsBad = !result.Success;
            ResultText = result.Message;
            IsConfirming = false;
            if (result.Success) await afterRemoved();
        }
        finally
        {
            IsRemoving = false;
            ProgressText = "";
            _cts = null;
            await RefreshAsync();
        }
    }
}
