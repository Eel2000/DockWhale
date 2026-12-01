using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docker.DotNet.Models;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>The "Pull image" panel on the Images page: name box, host hint, live progress, result.</summary>
public sealed partial class PullImageViewModel(DockerService docker, Func<int?> hostBuild, Func<Task> reload, Func<string, ImageItem?> findImage, RegistryStore? registries = null) : ViewModelBase
{
    private CancellationTokenSource? _cts;

    [ObservableProperty] public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PullCommand))]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PullCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(ShowCancel))]
    public partial bool IsPulling { get; set; }

    public bool CanEdit => !IsPulling;
    public bool ShowCancel => IsPulling;

    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial bool IsIndeterminate { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "";

    /// <summary>The outcome message: "Pulled …", or why it failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(ResultIsGood), nameof(ResultShowsBad))]
    public partial string ResultText { get; set; } = "";

    [ObservableProperty] public partial bool ResultIsBad { get; set; }
    public bool HasResult => ResultText.Length > 0;
    public bool ResultIsGood => HasResult && !ResultIsBad;
    public bool ResultShowsBad => HasResult && ResultIsBad;

    partial void OnResultIsBadChanged(bool value)
    {
        OnPropertyChanged(nameof(ResultIsGood));
        OnPropertyChanged(nameof(ResultShowsBad));
    }

    // The hint follows what is typed, before anything is downloaded.
    public string HintText => ImageReference.Parse(Name) is { } r ? ImageAdvice.ForTag(r.Tag, hostBuild()) : "";
    public bool HasHint => HintText.Length > 0;
    public bool HintIsBad
    {
        get
        {
            if (ImageReference.Parse(Name) is not { } r || ImageTags.WindowsBuild(r.Tag) is not { } build) return false;
            return WindowsBuild.Runs("windows", $"10.0.{build}.0", hostBuild()) is ImageRuns.NeedsHyperV or ImageRuns.Unsupported;
        }
    }
    public bool HintIsGood => HasHint && !HintIsBad;

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(HintText));
        OnPropertyChanged(nameof(HasHint));
        OnPropertyChanged(nameof(HintIsBad));
        OnPropertyChanged(nameof(HintIsGood));
    }

    [RelayCommand]
    private void Toggle()
    {
        if (IsPulling) return;
        IsOpen = !IsOpen;
        if (IsOpen) { ResultText = ""; StatusText = ""; }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    private bool CanPull() => !IsPulling && Name.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanPull))]
    private async Task PullAsync()
    {
        ResultText = "";
        if (ImageReference.Parse(Name) is not { } image)
        {
            ResultIsBad = true;
            ResultText = Strings.Pull_Invalid;
            return;
        }

        using var cts = _cts = new CancellationTokenSource();
        var progress = new PullProgress();
        IsPulling = true;
        IsIndeterminate = true;
        Percent = 0;
        StatusText = Strings.Pull_Contacting;

        // Progress<T> created here reports back on the UI thread.
        var report = new Progress<JSONMessage>(m =>
        {
            progress.Apply(m);
            if (progress.LayerCount == 0) return;
            IsIndeterminate = false;
            Percent = progress.Percent;
            StatusText = Strings.Pull_Progress.Fmt(progress.DoneCount, progress.LayerCount);
        });

        try
        {
            await docker.PullImageAsync(image, report, registries?.Find(RegistryNames.ServerFor(image.Repository)), cts.Token);
            await reload();
            ResultIsBad = false;
            ResultText = DoneText(image);
            Name = "";
        }
        catch (OperationCanceledException)
        {
            ResultIsBad = true;
            ResultText = Strings.Pull_Cancelled;
        }
        catch (Exception ex)
        {
            ResultIsBad = true;
            ResultText = Strings.Pull_Failed.Fmt(image.Display, PullErrors.Describe(ex.Message));
        }
        finally
        {
            IsPulling = false;
            IsIndeterminate = false;
            StatusText = "";
            _cts = null;
        }
    }

    /// <summary>"Pulled x:y." plus what the real build of the pulled image means on this host.</summary>
    private string DoneText(ImageReference image)
    {
        var text = Strings.Pull_Done.Fmt(image.Display);
        var advice = findImage(image.Display)?.AdviceText(hostBuild()) ?? "";
        return advice.Length > 0 ? text + " " + advice : text;
    }
}
