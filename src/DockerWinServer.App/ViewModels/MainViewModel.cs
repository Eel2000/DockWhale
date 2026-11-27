using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using AsyncAwaitBestPractices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;

namespace DockerWinServer.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly DockerService _docker = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private IDisposable? _live;

    public MainViewModel()
    {
        Endpoint = _settings.Endpoint ?? DockerService.ResolveDefaultEndpoint();
        HostVersion = HostReadiness.HostOsVersion();

        Setup.Finished += OnSetupFinished;
        // Show the wizard immediately on first run so the main UI never flashes before it.
        if (!_settings.SetupCompleted) Setup.Phase = SetupPhase.Detecting;

        // continueOnCapturedContext: true keeps onException on the UI thread so it can touch bindable properties.
        InitializeAsync().SafeFireAndForget(
            onException: ex => ErrorMessage = $"Startup failed: {ex.Message}",
            continueOnCapturedContext: true);
    }

    public SetupViewModel Setup { get; } = new();

    public ObservableCollection<ContainerItem> Containers { get; } = [];
    public ObservableCollection<ImageItem> Images { get; } = [];
    public ObservableCollection<ReadinessCheck> Checks { get; } = [];

    public string HostVersion { get; }

    [ObservableProperty] public partial string Endpoint { get; set; } = "";
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool IsConnected { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "Not connected";
    [ObservableProperty] public partial string? ErrorMessage { get; set; }
    [ObservableProperty] public partial EngineInfo? Engine { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartContainerCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopContainerCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartContainerCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveContainerCommand))]
    public partial ContainerItem? SelectedContainer { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveImageCommand))]
    public partial ImageItem? SelectedImage { get; set; }

    public bool HasProblems => Checks.Any(c => c.Status == CheckStatus.Error);

    private async Task InitializeAsync()
    {
        if (_settings.SetupCompleted)
        {
            await RunChecksAsync();
            await ConnectAsync();
            return;
        }

        var installRequested = Environment.GetCommandLineArgs().Contains(SetupViewModel.InstallArgument);
        await Setup.StartAsync(installRequested);
    }

    private void OnSetupFinished(EngineChoice choice)
    {
        // None means a reboot is pending: keep asking next launch so the install can resume.
        if (choice != EngineChoice.None)
        {
            _settings.SetupCompleted = true;
            _settings.EngineChoice = choice;
            _settings.Save();
        }

        Func<Task> next = async () => { await RunChecksAsync(); await ConnectAsync(); };
        next().SafeFireAndForget(
            onException: ex => ErrorMessage = ex.Message,
            continueOnCapturedContext: true);
    }

    [RelayCommand]
    private Task ShowSetupAsync() => Setup.StartAsync();

    [RelayCommand]
    private async Task RunChecksAsync()
    {
        var results = await Task.Run(HostReadiness.Run);
        Checks.Clear();
        foreach (var c in results) Checks.Add(c);
        OnPropertyChanged(nameof(HasProblems));
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        await Guard(async () =>
        {
            StatusText = "Connecting…";
            try
            {
                await _docker.ConnectAsync(Endpoint);
                IsConnected = true;
                await LoadAllAsync();
                StatusText = $"Connected · Docker {Engine?.Version}";
                StartLiveUpdates();
            }
            catch
            {
                StopLiveUpdates();
                IsConnected = false;
                Engine = null;
                Containers.Clear();
                Images.Clear();
                StatusText = "Not connected";
                throw;
            }
        }, friendlyPrefix: "Could not connect to the Docker engine. Check the Dashboard for host readiness. ");
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!IsConnected) { await ConnectAsync(); return; }
        await Guard(LoadAllAsync);
    }

    /// <summary>
    /// Rx pipeline: Docker event stream → debounce → reconnect on failure → marshal to the UI thread → reload lists.
    /// Replaces manual refreshing, so changes made from the CLI or other tools show up live.
    /// </summary>
    private void StartLiveUpdates()
    {
        StopLiveUpdates();
        var changes = _docker.Changes();
        if (_uiContext is not null) changes = changes.ObserveOn(_uiContext);
        _live = changes.Subscribe(_ =>
            ReloadSilentlyAsync().SafeFireAndForget(continueOnCapturedContext: true));
    }

    private void StopLiveUpdates()
    {
        _live?.Dispose();
        _live = null;
    }

    private async Task ReloadSilentlyAsync()
    {
        if (IsBusy || !IsConnected) return; // user-triggered actions reload on completion themselves
        try { await LoadAllAsync(); }
        catch { /* transient (engine restarting); the next event or reconnect will refresh */ }
    }

    private async Task LoadAllAsync()
    {
        Engine = await _docker.GetEngineInfoAsync();
        var containers = await _docker.ListContainersAsync();
        var images = await _docker.ListImagesAsync();

        var selectedContainerId = SelectedContainer?.Id;
        var selectedImageId = SelectedImage?.Id;

        Containers.Clear();
        foreach (var c in containers) Containers.Add(c);
        Images.Clear();
        foreach (var i in images) Images.Add(i);

        SelectedContainer = Containers.FirstOrDefault(c => c.Id == selectedContainerId);
        SelectedImage = Images.FirstOrDefault(i => i.Id == selectedImageId);
    }

    private bool HasContainer() => SelectedContainer is not null && IsConnected;
    private bool HasImage() => SelectedImage is not null && IsConnected;

    [RelayCommand(CanExecute = nameof(HasContainer))]
    private Task StartContainerAsync() => ContainerAction(id => _docker.StartContainerAsync(id));

    [RelayCommand(CanExecute = nameof(HasContainer))]
    private Task StopContainerAsync() => ContainerAction(id => _docker.StopContainerAsync(id));

    [RelayCommand(CanExecute = nameof(HasContainer))]
    private Task RestartContainerAsync() => ContainerAction(id => _docker.RestartContainerAsync(id));

    // Not forced: the engine refuses to remove a running container, which is the safe default.
    [RelayCommand(CanExecute = nameof(HasContainer))]
    private Task RemoveContainerAsync() => ContainerAction(id => _docker.RemoveContainerAsync(id, force: false));

    [RelayCommand(CanExecute = nameof(HasImage))]
    private async Task RemoveImageAsync()
    {
        if (SelectedImage is not { } image) return;
        await Guard(async () =>
        {
            await _docker.RemoveImageAsync(image.Id, force: false);
            await LoadAllAsync();
        });
    }

    private async Task ContainerAction(Func<string, Task> action)
    {
        if (SelectedContainer is not { } container) return;
        await Guard(async () =>
        {
            await action(container.Id);
            await LoadAllAsync();
        });
    }

    private async Task Guard(Func<Task> work, string friendlyPrefix = "")
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            ErrorMessage = friendlyPrefix + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnIsConnectedChanged(bool value)
    {
        StartContainerCommand.NotifyCanExecuteChanged();
        StopContainerCommand.NotifyCanExecuteChanged();
        RestartContainerCommand.NotifyCanExecuteChanged();
        RemoveContainerCommand.NotifyCanExecuteChanged();
        RemoveImageCommand.NotifyCanExecuteChanged();
    }
}
