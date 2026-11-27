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
        ? "Start it and use it"
        : "Use the existing Docker";

    public async Task StartAsync(bool installImmediately = false)
    {
        Phase = SetupPhase.Detecting;
        Headline = "Setting up Docker";
        Message = "Looking for an existing Docker engine on this server…";
        Details.Clear();

        EngineDetection detection;
        try
        {
            detection = await EngineDetector.DetectAsync();
        }
        catch (Exception ex)
        {
            Fail("Could not inspect this server: " + ex.Message);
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
            Headline = "Docker is already on this server";
            Message = "Do you want to use it, or connect somewhere else?";
            if (d.ServiceInstalled)
                Details.Add($"Docker service: {d.ServiceStatus}" + (d.EngineVersion is null ? "" : $" — {d.EngineVersion}"));
            if (d.ServiceBinaryPath is not null) Details.Add("Engine: " + d.ServiceBinaryPath);
            if (d.DockerDesktopDetected) Details.Add("Docker Desktop was detected on this machine.");
            Details.Add(d.PipeAvailable ? "The Docker API pipe is available." : "The Docker API pipe is not available yet.");
        }
        else
        {
            Headline = "No Docker engine found";
            Message = "I can install the free Docker Engine for you and turn on the Windows Containers feature. " +
                      "This needs administrator rights and may require a restart.";
            Details.Add(d.ContainersFeatureLikely
                ? "Windows container support looks present."
                : "Windows container support is not enabled yet.");
            Details.Add("Source: download.docker.com (official Docker static binaries, over HTTPS).");
            Details.Add($"Installs to: {EngineInstaller.InstallDir}");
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
                Message = "Could not start the Docker service (administrator rights may be required): " + ex.Message;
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
            Message = "Windows will ask for permission to continue as administrator…";
            if (Elevation.RestartElevated(InstallArgument))
                (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            else
                Message = "Administrator permission was declined, so the engine was not installed.";
            return;
        }
        await RunInstallAsync();
    }

    private async Task RunInstallAsync()
    {
        Log.Clear();
        Percent = 0;
        IsIndeterminate = true;
        Headline = "Installing Docker Engine";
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
        Headline = result.RebootRequired ? "Restart required" : "Docker is ready";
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
        Headline = "Setup did not finish";
        Message = message;
        Phase = SetupPhase.Failed;
    }

    private void Complete(EngineChoice choice)
    {
        Phase = SetupPhase.Hidden;
        Finished?.Invoke(choice);
    }
}
