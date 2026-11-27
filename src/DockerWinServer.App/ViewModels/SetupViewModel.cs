using System;
using System.Collections.ObjectModel;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

public enum SetupPhase { Hidden, Detecting, Choose, Installing, Done, Failed }

/// <summary>
/// First-run wizard. Detects an existing Docker engine and asks whether to use it; if none exists
/// it offers to install one. Raises <see cref="Finished"/> with the user's choice.
/// </summary>
public partial class SetupViewModel : ViewModelBase
{
    public const string InstallArgument = "--install-engine";

    private CancellationTokenSource? _installCts;

    public event Action<EngineChoice>? Finished;

    public ObservableCollection<string> Details { get; } = [];
    public ObservableCollection<string> Log { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible), nameof(IsDetecting), nameof(IsChoose), nameof(IsInstalling), nameof(IsDone), nameof(IsFailed))]
    public partial SetupPhase Phase { get; set; } = SetupPhase.Hidden;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExisting), nameof(HasNoEngine), nameof(UseExistingLabel))]
    public partial EngineDetection? Detection { get; set; }

    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial string StepText { get; set; } = "";
    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial bool IsIndeterminate { get; set; } = true;
    [ObservableProperty] public partial bool RebootRequired { get; set; }

    public bool IsVisible => Phase != SetupPhase.Hidden;
    public bool IsDetecting => Phase == SetupPhase.Detecting;
    public bool IsChoose => Phase == SetupPhase.Choose;
    public bool IsInstalling => Phase == SetupPhase.Installing;
    public bool IsDone => Phase == SetupPhase.Done;
    public bool IsFailed => Phase == SetupPhase.Failed;

    public bool HasExisting => Detection?.HasExistingEngine == true;
    public bool HasNoEngine => Detection is not null && !Detection.HasExistingEngine;
    public string UseExistingLabel => Detection?.ServiceStopped == true
        ? Strings.Setup_StartAndUse
        : Strings.Setup_UseExisting;

    public async Task StartAsync(bool installImmediately = false)
    {
        Phase = SetupPhase.Detecting;
        Headline = Strings.Setup_Headline_Working;
        Message = Strings.Setup_Detecting;
        Details.Clear();

        EngineDetection detection;
        try
        {
            detection = await EngineDetector.DetectAsync();
        }
        catch (Exception ex)
        {
            Fail(Strings.Setup_InspectFailed.Fmt(ex.Message));
            return;
        }

        Detection = detection;
        BuildSummary(detection);

        // Relaunched through UAC after the user already chose "Install": don't ask again.
        if (installImmediately && !detection.HasExistingEngine)
            await RunInstallAsync();
        else
            Phase = SetupPhase.Choose;
    }

    private void BuildSummary(EngineDetection d)
    {
        Details.Clear();
        if (d.HasExistingEngine)
        {
            Headline = Strings.Setup_Found_Headline;
            Message = Strings.Setup_Found_Question;
            if (d.ServiceInstalled)
                Details.Add(d.EngineVersion is null
                    ? Strings.Setup_Detail_Service.Fmt(d.ServiceStatus)
                    : Strings.Setup_Detail_ServiceVersion.Fmt(d.ServiceStatus, d.EngineVersion));
            if (d.ServiceBinaryPath is not null) Details.Add(Strings.Setup_Detail_Engine.Fmt(d.ServiceBinaryPath));
            if (d.DockerDesktopDetected) Details.Add(Strings.Setup_Detail_Desktop);
            Details.Add(d.PipeAvailable ? Strings.Setup_Detail_Reachable : Strings.Setup_Detail_NotReachable);
        }
        else
        {
            Headline = Strings.Setup_None_Headline;
            Message = Strings.Setup_None_Question;
            Details.Add(d.ContainersFeatureLikely ? Strings.Setup_Detail_ContainersOk : Strings.Setup_Detail_ContainersNo);
            Details.Add(Strings.Setup_Detail_Source);
            Details.Add(Strings.Setup_Detail_InstallsTo.Fmt(EngineInstaller.InstallDir));
        }
    }

    [RelayCommand]
    private async Task UseExistingAsync()
    {
        if (Detection?.ServiceStopped == true)
        {
            try
            {
                using var sc = new ServiceController(EngineDetector.ServiceName);
                sc.Start();
                await Task.Run(() => sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60)));
            }
            catch (Exception ex)
            {
                Message = Strings.Setup_ServiceStartFailed.Fmt(ex.Message);
                return;
            }
        }
        Complete(EngineChoice.Existing);
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (!Elevation.IsAdministrator())
        {
            Message = Strings.Setup_Elevating;
            if (Elevation.RestartElevated(InstallArgument))
                (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            else
                Message = Strings.Setup_ElevationDeclined;
            return;
        }
        await RunInstallAsync();
    }

    private async Task RunInstallAsync()
    {
        Log.Clear();
        Percent = 0;
        IsIndeterminate = true;
        Headline = Strings.Setup_Installing_Headline;
        Phase = SetupPhase.Installing;
        _installCts = new CancellationTokenSource();

        var progress = new Progress<SetupProgress>(p =>
        {
            StepText = p.Message;
            if (p.Percent is { } pct) { IsIndeterminate = false; Percent = pct; }
            else IsIndeterminate = true;
            if (Log.Count == 0 || Log[^1] != p.Message && p.Percent is null) Log.Add(p.Message);
        });

        var result = await new EngineInstaller().InstallAsync(progress, _installCts.Token);
        _installCts.Dispose();
        _installCts = null;

        if (!result.Success) { Fail(result.Message); return; }

        RebootRequired = result.RebootRequired;
        Headline = result.RebootRequired ? Strings.Setup_Restart_Headline : Strings.Setup_Ready_Headline;
        Message = result.Message;
        Phase = SetupPhase.Done;
    }

    [RelayCommand]
    private void CancelInstall() => _installCts?.Cancel();

    [RelayCommand]
    private void Skip() => Complete(EngineChoice.Skipped);

    [RelayCommand]
    private async Task RetryAsync() => await StartAsync();

    [RelayCommand]
    private void Continue() => Complete(RebootRequired ? EngineChoice.None : EngineChoice.Installed);

    private void Fail(string message)
    {
        Headline = Strings.Setup_Failed_Headline;
        Message = UserText.Sanitize(message);
        Phase = SetupPhase.Failed;
    }

    private void Complete(EngineChoice choice)
    {
        Phase = SetupPhase.Hidden;
        Finished?.Invoke(choice);
    }
}
