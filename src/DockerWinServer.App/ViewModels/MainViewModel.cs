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
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly DockerService _docker = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private IDisposable? _live;

    public MainViewModel()
    {
        // Blank means "the engine on this server": the connection details of the local engine are never shown.
        Endpoint = _settings.Endpoint ?? "";
        ShowEndpoint = _settings.EngineChoice == EngineChoice.Skipped || !string.IsNullOrEmpty(_settings.Endpoint);
        HostVersion = HostReadiness.HostOsVersion();
        Compose = new ComposeViewModel(() => _docker.Endpoint, ReloadSilentlyAsync);

        Setup.Finished += OnSetupFinished;
        // Show the wizard immediately on first run so the main UI never flashes before it.
        if (!_settings.SetupCompleted) Setup.Phase = SetupPhase.Detecting;

        // continueOnCapturedContext: true keeps onException on the UI thread so it can touch bindable properties.
        InitializeAsync().SafeFireAndForget(
            onException: ex => ErrorMessage = UserText.Sanitize(Strings.Error_StartupFailed.Fmt(ex.Message)),
            continueOnCapturedContext: true);
    }

    public SetupViewModel Setup { get; } = new();
    public ComposeViewModel Compose { get; }

    /// <summary>Index of the selected tab: 0 Dashboard, 1 Containers, 2 Stacks, 3 Images.</summary>
    [ObservableProperty] public partial int SelectedTab { get; set; }

    public ObservableCollection<ContainerItem> Containers { get; } = [];
    public ObservableCollection<ImageItem> Images { get; } = [];
    public ObservableCollection<ReadinessCheck> Checks { get; } = [];

    public string HostVersion { get; }

    public string ReadinessSubtitle => Strings.Readiness_Subtitle.Fmt(HostVersion);

    /// <summary>Address of another server's engine. Empty = the engine on this server.</summary>
    [ObservableProperty] public partial string Endpoint { get; set; } = "";

    /// <summary>The endpoint box is advanced UI: hidden unless the user chose to connect to another server.</summary>
    [ObservableProperty] public partial bool ShowEndpoint { get; set; }

    [RelayCommand]
    private async Task ToggleEndpointAsync()
    {
        ShowEndpoint = !ShowEndpoint;
        if (ShowEndpoint) return;

        // Back to this server.
        Endpoint = "";
        _settings.Endpoint = null;
        _settings.Save();
        await ConnectAsync();
    }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool IsConnected { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = Strings.Status_NotConnected;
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
            await RunStartupActionsAsync();
            return;
        }

        var installRequested = Environment.GetCommandLineArgs().Contains(SetupViewModel.InstallArgument);
        await Setup.StartAsync(installRequested);
    }

    private void OnSetupFinished(EngineChoice choice)
    {
        // The user wants to connect elsewhere, so reveal the address box.
        if (choice == EngineChoice.Skipped) ShowEndpoint = true;

        // None means a reboot is pending: keep asking next launch so the install can resume.
        if (choice != EngineChoice.None)
        {
            _settings.SetupCompleted = true;
            _settings.EngineChoice = choice;
            _settings.Save();
        }

        Func<Task> next = async () => { await RunChecksAsync(); await ConnectAsync(); await RunStartupActionsAsync(); };
        next().SafeFireAndForget(
            onException: ex => ErrorMessage = UserText.Sanitize(ex.Message),
            continueOnCapturedContext: true);
    }

    [RelayCommand]
    private Task ShowSetupAsync() => Setup.StartAsync();

    /// <summary>Actions requested on the command line, e.g. after a UAC relaunch for "Install Docker Compose".</summary>
    private async Task RunStartupActionsAsync()
    {
        if (!Environment.GetCommandLineArgs().Contains(ComposeViewModel.InstallArgument)) return;
        SelectedTab = 2;
        await Compose.InstallCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task RunChecksAsync()
    {
        var results = await Task.Run(HostReadiness.Run);
        await Compose.DetectAsync();

        Checks.Clear();
        foreach (var c in results) Checks.Add(c);
        Checks.Add(Compose.Info is { Available: true } info
            ? new ReadinessCheck(Strings.Readiness_Compose_Name, CheckStatus.Ok, Strings.Readiness_Compose_Ok.Fmt(info.Version))
            : new ReadinessCheck(Strings.Readiness_Compose_Name, CheckStatus.Warning,
                Strings.Readiness_Compose_Missing, Strings.Readiness_Compose_Fix));
        OnPropertyChanged(nameof(HasProblems));
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        await Guard(async () =>
        {
            StatusText = Strings.Status_Connecting;
            try
            {
                await _docker.ConnectAsync(Endpoint);
                IsConnected = true;
                _settings.Endpoint = string.IsNullOrWhiteSpace(Endpoint) ? null : Endpoint.Trim();
                _settings.Save();
                await LoadAllAsync();
                StatusText = Strings.Status_Connected.Fmt(Engine?.Version);
                StartLiveUpdates();
                await Compose.ReloadAsync();
            }
            catch
            {
                StopLiveUpdates();
                IsConnected = false;
                Engine = null;
                Containers.Clear();
                Images.Clear();
                StatusText = Strings.Status_NotConnected;
                throw;
            }
        }, describeError: ex => Strings.Error_ConnectFailed.Fmt(ex.Message));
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
        try
        {
            await LoadAllAsync();
            if (!Compose.IsBusy) await Compose.ReloadAsync();
        }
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

    private async Task Guard(Func<Task> work, Func<Exception, string>? describeError = null)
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
            ErrorMessage = UserText.Sanitize(describeError?.Invoke(ex) ?? ex.Message);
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
