using System;
using System.Collections.Generic;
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

    private IReadOnlyList<ContainerItem> _allContainers = [];
    private IReadOnlyList<ImageItem> _allImages = [];

    public MainViewModel()
    {
        // Blank means "the engine on this server": the connection details of the local engine are never shown.
        Endpoint = _settings.Endpoint ?? "";
        ShowEndpoint = _settings.EngineChoice == EngineChoice.Skipped || !string.IsNullOrEmpty(_settings.Endpoint);
        HostVersion = HostReadiness.HostOsVersion();
        Compose = new ComposeViewModel(() => _docker.Endpoint, ReloadSilentlyAsync);

        Setup.Finished += OnSetupFinished;
        // Show the wizard immediately when it may be needed, so the main UI never flashes before it.
        if (!_settings.SetupCompleted || ShouldRecheckForEngine) Setup.Phase = SetupPhase.Detecting;

        // continueOnCapturedContext: true keeps onException on the UI thread so it can touch bindable properties.
        InitializeAsync().SafeFireAndForget(
            onException: ex => ErrorMessage = UserText.Sanitize(Strings.Error_StartupFailed.Fmt(ex.Message)),
            continueOnCapturedContext: true);
    }

    public SetupViewModel Setup { get; } = new();
    public ComposeViewModel Compose { get; }

    // ---- Navigation -------------------------------------------------------------------------------------------

    /// <summary>Selected sidebar page: 0 Containers, 1 Images, 2 Stacks, 3 Engine.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContainersPage), nameof(IsImagesPage), nameof(IsStacksPage), nameof(IsEnginePage))]
    public partial int SelectedTab { get; set; }

    public bool IsContainersPage => SelectedTab == 0;
    public bool IsImagesPage => SelectedTab == 1;
    public bool IsStacksPage => SelectedTab == 2;
    public bool IsEnginePage => SelectedTab == 3;

    // ---- Lists (what the user sees: already filtered) ---------------------------------------------------------

    public ObservableCollection<ContainerItem> Containers { get; } = [];
    public ObservableCollection<ImageItem> Images { get; } = [];
    public ObservableCollection<ReadinessCheck> Checks { get; } = [];

    [ObservableProperty] public partial string ContainerFilter { get; set; } = "";
    [ObservableProperty] public partial bool OnlyRunning { get; set; }
    [ObservableProperty] public partial string ImageFilter { get; set; } = "";

    [ObservableProperty] public partial bool HasNoContainers { get; set; } = true;
    [ObservableProperty] public partial bool HasNoImages { get; set; } = true;
    [ObservableProperty] public partial string ImagesSummary { get; set; } = "";

    [ObservableProperty] public partial ContainerItem? SelectedContainer { get; set; }
    [ObservableProperty] public partial ImageItem? SelectedImage { get; set; }

    partial void OnContainerFilterChanged(string value) => ApplyContainerFilter();
    partial void OnOnlyRunningChanged(bool value) => ApplyContainerFilter();
    partial void OnImageFilterChanged(string value) => ApplyImageFilter();

    private void ApplyContainerFilter()
    {
        var term = ContainerFilter?.Trim() ?? "";
        var visible = _allContainers.Where(c =>
            (!OnlyRunning || c.IsRunning) &&
            (term.Length == 0 ||
             c.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             c.Image.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             c.Id.StartsWith(term, StringComparison.OrdinalIgnoreCase))).ToList();

        var selectedId = SelectedContainer?.Id;
        Containers.Clear();
        foreach (var c in visible) Containers.Add(c);
        SelectedContainer = Containers.FirstOrDefault(c => c.Id == selectedId);
        HasNoContainers = Containers.Count == 0;
    }

    private void ApplyImageFilter()
    {
        var term = ImageFilter?.Trim() ?? "";
        var visible = _allImages.Where(i =>
            term.Length == 0 ||
            i.Repository.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            i.Tag.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            i.ShortId.StartsWith(term, StringComparison.OrdinalIgnoreCase)).ToList();

        var selectedId = SelectedImage?.Id;
        Images.Clear();
        foreach (var i in visible) Images.Add(i);
        SelectedImage = Images.FirstOrDefault(i => i.Id == selectedId);
        HasNoImages = Images.Count == 0;
        ImagesSummary = Strings.Images_Summary.Fmt(_allImages.Count);
    }

    // ---- Connection and status bar ----------------------------------------------------------------------------

    public string HostVersion { get; }

    public string ReadinessSubtitle => Strings.Readiness_Subtitle.Fmt(HostVersion);

    /// <summary>Address of another server's engine. Empty = the engine on this server.</summary>
    [ObservableProperty] public partial string Endpoint { get; set; } = "";

    /// <summary>The endpoint box is advanced UI: hidden unless the user chose to connect to another server.</summary>
    [ObservableProperty] public partial bool ShowEndpoint { get; set; }

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool IsConnected { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = Strings.Status_NotConnected;
    [ObservableProperty] public partial string? ErrorMessage { get; set; }
    [ObservableProperty] public partial EngineInfo? Engine { get; set; }

    /// <summary>Status bar, left: "Engine running" / "Engine stopped".</summary>
    public string EngineStatusText => IsConnected ? Strings.Engine_Running : Strings.Engine_Stopped;

    /// <summary>Status bar, right: where we are connected, in plain words. Never shows how the local engine is reached.</summary>
    public string ConnectionText => IsConnected
        ? Strings.StatusBar_Connection.Fmt(UserText.DescribeEndpoint(_docker.Endpoint))
        : Strings.Status_NotConnected;

    public string EngineVersionText => Engine is null ? "" : Strings.StatusBar_Version.Fmt(Engine.Version);

    partial void OnIsConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(EngineStatusText));
        OnPropertyChanged(nameof(ConnectionText));
    }

    partial void OnEngineChanged(EngineInfo? value) => OnPropertyChanged(nameof(EngineVersionText));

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

    public bool HasProblems => Checks.Any(c => c.Status == CheckStatus.Error);

    /// <summary>
    /// The user skipped setup but has not pointed the app at another server. If this server still has no engine,
    /// keep suggesting the install on launch instead of silently showing an empty window.
    /// </summary>
    private bool ShouldRecheckForEngine =>
        _settings.SetupCompleted && _settings.EngineChoice == EngineChoice.Skipped && string.IsNullOrEmpty(_settings.Endpoint);

    private async Task InitializeAsync()
    {
        var installRequested = Environment.GetCommandLineArgs().Contains(SetupViewModel.InstallArgument);

        if (ShouldRecheckForEngine)
        {
            var detection = await EngineDetector.DetectAsync();
            if (!detection.HasExistingEngine)
            {
                await Setup.StartAsync(installRequested);
                return;
            }
            Setup.Phase = SetupPhase.Hidden; // an engine appeared since the user skipped; carry on normally
        }

        if (_settings.SetupCompleted)
        {
            await RunChecksAsync();
            await ConnectAsync();
            await RunStartupActionsAsync();
            return;
        }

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
                _allContainers = [];
                _allImages = [];
                ApplyContainerFilter();
                ApplyImageFilter();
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
        _allContainers = await _docker.ListContainersAsync();
        _allImages = await _docker.ListImagesAsync();
        ApplyContainerFilter();
        ApplyImageFilter();
    }

    // ---- Per-row actions: each command receives the row it was clicked on -------------------------------------

    [RelayCommand]
    private Task StartContainerAsync(ContainerItem? item) => ContainerAction(item, id => _docker.StartContainerAsync(id));

    [RelayCommand]
    private Task StopContainerAsync(ContainerItem? item) => ContainerAction(item, id => _docker.StopContainerAsync(id));

    [RelayCommand]
    private Task RestartContainerAsync(ContainerItem? item) => ContainerAction(item, id => _docker.RestartContainerAsync(id));

    // Not forced: the engine refuses to remove a running container, which is the safe default.
    [RelayCommand]
    private Task RemoveContainerAsync(ContainerItem? item) => ContainerAction(item, id => _docker.RemoveContainerAsync(id, force: false));

    [RelayCommand]
    private async Task RemoveImageAsync(ImageItem? image)
    {
        if (image is null) return;
        await Guard(async () =>
        {
            await _docker.RemoveImageAsync(image.Id, force: false);
            await LoadAllAsync();
        });
    }

    private async Task ContainerAction(ContainerItem? container, Func<string, Task> action)
    {
        if (container is null) return;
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
}
