using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Styling;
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
    private readonly RegistryStore _registryStore = new();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private IDisposable? _live;

    private IReadOnlyList<ContainerItem> _allContainers = [];
    private IReadOnlyList<ImageItem> _allImages = [];
    private readonly HashSet<string> _selectedIds = [];

    public MainViewModel()
    {
        // Blank means "the engine on this server": the connection details of the local engine are never shown.
        Endpoint = _settings.Endpoint ?? "";
        ShowEndpoint = _settings.EngineChoice == EngineChoice.Skipped || !string.IsNullOrEmpty(_settings.Endpoint);
        HostVersion = HostReadiness.HostOsVersion();
        Compose = new ComposeViewModel(() => _docker.Endpoint, ReloadSilentlyAsync);
        Volumes = new VolumesViewModel(_docker, () => _allContainers, work => Guard(work));
        Networks = new NetworksViewModel(_docker, work => Guard(work));
        Logs = new LogsViewModel(_docker, () => _allContainers, () => IsConnected, work => Guard(work));
        Pull = new PullImageViewModel(_docker, () => Engine?.HostBuild, LoadAllAsync, name => _allImages.FirstOrDefault(i => i.FullName == name), _registryStore);
        Run = new RunContainerViewModel(_docker, LoadAllAsync, _registryStore);
        ImageActions = new ImageActionsViewModel(_docker, _registryStore, () => SelectedImage, LoadAllAsync);
        Registries = new RegistriesViewModel(_docker, _registryStore);
        Hub = new DockerHubViewModel(new DockerHubClient(), () => Engine?.HostBuild, name =>
        {
            Pull.Name = name;
            if (Pull.PullCommand.CanExecute(null)) Pull.PullCommand.Execute(null);
        });
        EngineRemoval = new EngineRemovalViewModel(
            () => Task.Run(() => EngineUninstaller.CanRemoveAsync()),
            (deleteData, progress, ct) => new EngineUninstaller().RemoveAsync(deleteData, progress, ct),
            AfterEngineRemoved);
        Registries.Reload();

        ThemeIndex = _settings.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        ApplyTheme();

        // The Health summary ("6 of 7 checks pass") must follow the list itself, not depend on who changed it.
        Checks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HealthSummary));
            OnPropertyChanged(nameof(HasProblems));
        };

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

    /// <summary>Selected sidebar page; see <see cref="Pages"/> for the numbering.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContainersPage), nameof(IsImagesPage), nameof(IsVolumesPage), nameof(IsNetworksPage),
        nameof(IsLogsPage), nameof(IsStacksPage), nameof(IsHealthPage), nameof(IsSettingsPage),
        nameof(ShowContainerList), nameof(ShowContainerDetail))]
    public partial int SelectedTab { get; set; }

    // ---- One container's page ---------------------------------------------------------------------------------

    /// <summary>The open container page, or null while the list is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContainerList), nameof(ShowContainerDetail))]
    public partial ContainerDetailViewModel? Detail { get; set; }

    public bool ShowContainerList => IsContainersPage && Detail is null;
    public bool ShowContainerDetail => IsContainersPage && Detail is not null;

    [RelayCommand]
    private void OpenContainer(ContainerRow? row)
    {
        if (row is null || !IsConnected) return;
        CloseDetail();
        var detail = new ContainerDetailViewModel(_docker, row.Item, work => Guard(work), CloseDetail, LoadAllAsync);
        Detail = detail;
        detail.Start();
    }

    private void CloseDetail()
    {
        Detail?.Dispose();
        Detail = null;
    }

    /// <summary>Keeps an open container page in step with the list: new state, or closed if the container is gone.</summary>
    private void SyncDetail()
    {
        if (Detail is not { } detail) return;
        if (_allContainers.FirstOrDefault(c => c.Id == detail.Container.Id) is { } fresh) detail.Update(fresh);
        else CloseDetail();
    }

    public bool IsContainersPage => SelectedTab == Pages.Containers;
    public bool IsImagesPage => SelectedTab == Pages.Images;
    public bool IsVolumesPage => SelectedTab == Pages.Volumes;
    public bool IsNetworksPage => SelectedTab == Pages.Networks;
    public bool IsLogsPage => SelectedTab == Pages.Logs;
    public bool IsStacksPage => SelectedTab == Pages.Stacks;
    public bool IsHealthPage => SelectedTab == Pages.Health;
    public bool IsSettingsPage => SelectedTab == Pages.Settings;

    public VolumesViewModel Volumes { get; }
    public NetworksViewModel Networks { get; }
    public LogsViewModel Logs { get; }
    public PullImageViewModel Pull { get; }
    public RunContainerViewModel Run { get; }
    public ImageActionsViewModel ImageActions { get; }
    public RegistriesViewModel Registries { get; }
    public DockerHubViewModel Hub { get; }
    public EngineRemovalViewModel EngineRemoval { get; }

    /// <summary>The engine is gone: forget the connection and everything read from it.</summary>
    private Task AfterEngineRemoved()
    {
        StopLiveUpdates();
        IsConnected = false;
        Engine = null;
        _allContainers = [];
        _allImages = [];
        RebuildContainers();
        RebuildImages();
        Volumes.Clear();
        Networks.Clear();
        Logs.Clear();
        CloseDetail();
        StatusText = Strings.Status_NotConnected;
        return Task.CompletedTask;
    }

    /// <summary>Opens the Run form on the Containers page with the selected image filled in.</summary>
    [RelayCommand]
    private void RunSelectedImage()
    {
        if (SelectedImage is not { } image) return;
        SelectedTab = Pages.Containers;
        Run.Open(image.FullName);
    }

    [RelayCommand]
    private void OpenSettings() => SelectedTab = Pages.Settings;

    /// <summary>Volumes and networks load when their page opens: the volume-size report can be slow on large hosts.</summary>
    partial void OnSelectedTabChanged(int value)
    {
        // The Remove Docker Engine button depends on what is installed right now.
        if (value == Pages.Settings) EngineRemoval.RefreshAsync().SafeFireAndForget(continueOnCapturedContext: true);

        // Log and event streams only run while their page is open.
        if (value == Pages.Logs) Logs.Activate();
        else Logs.Deactivate();

        // A container page keeps its streams only while it is on screen.
        if (value == Pages.Containers) Detail?.Start();
        else Detail?.Suspend();

        if (IsConnected && value is Pages.Volumes or Pages.Networks)
            Guard(LoadActivePageDataAsync).SafeFireAndForget(continueOnCapturedContext: true);
    }

    private Task LoadActivePageDataAsync() => SelectedTab switch
    {
        Pages.Volumes => Volumes.LoadAsync(),
        Pages.Networks => Networks.LoadAsync(),
        _ => Task.CompletedTask,
    };

    // ---- Search and filters -----------------------------------------------------------------------------------

    /// <summary>The global search box; filters both the container and image lists.</summary>
    [ObservableProperty] public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterRunning), nameof(IsFilterStopped), nameof(IsFilterAttention))]
    public partial ContainerFilterKind Filter { get; set; } = ContainerFilterKind.All;

    public bool IsFilterAll => Filter == ContainerFilterKind.All;
    public bool IsFilterRunning => Filter == ContainerFilterKind.Running;
    public bool IsFilterStopped => Filter == ContainerFilterKind.Stopped;
    public bool IsFilterAttention => Filter == ContainerFilterKind.Attention;

    [ObservableProperty] public partial string AllChipText { get; set; } = Strings.Filter_All.Fmt(0);
    [ObservableProperty] public partial string RunningChipText { get; set; } = Strings.Filter_Running.Fmt(0);
    [ObservableProperty] public partial string StoppedChipText { get; set; } = Strings.Filter_Stopped.Fmt(0);
    [ObservableProperty] public partial string AttentionChipText { get; set; } = Strings.Filter_Attention.Fmt(0);

    [RelayCommand]
    private void SetFilter(ContainerFilterKind kind) => Filter = kind;

    partial void OnSearchTextChanged(string value)
    {
        RebuildContainers();
        RebuildImages();
        Volumes.ApplySearch(value);
        Networks.ApplySearch(value);
    }

    partial void OnFilterChanged(ContainerFilterKind value) => RebuildContainers();

    // ---- Containers -------------------------------------------------------------------------------------------

    public ObservableCollection<ContainerGroup> Groups { get; } = [];
    public ObservableCollection<AlertItem> Alerts { get; } = [];

    [ObservableProperty] public partial bool HasNoContainers { get; set; } = true;
    [ObservableProperty] public partial string FooterContainers { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(StartSelectedCommand), nameof(StopSelectedCommand), nameof(RestartSelectedCommand), nameof(AskDeleteCommand))]
    public partial int SelectedCount { get; set; }

    public bool HasSelection => SelectedCount > 0;

    [ObservableProperty] public partial bool ShowDeleteConfirm { get; set; }
    [ObservableProperty] public partial string DeleteConfirmText { get; set; } = "";

    private IEnumerable<ContainerItem> SelectedItems() =>
        Groups.SelectMany(g => g.Rows).Where(r => r.IsSelected).Select(r => r.Item);

    private void OnSelectionChanged()
    {
        _selectedIds.Clear();
        foreach (var item in SelectedItems()) _selectedIds.Add(item.Id);
        SelectedCount = _selectedIds.Count;
        if (SelectedCount == 0) ShowDeleteConfirm = false;
    }

    private void RebuildContainers()
    {
        var term = SearchText?.Trim() ?? "";
        bool Matches(ContainerItem c) =>
            term.Length == 0
            || c.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || c.Image.Contains(term, StringComparison.OrdinalIgnoreCase)
            || c.Project.Contains(term, StringComparison.OrdinalIgnoreCase)
            || c.Id.StartsWith(term, StringComparison.OrdinalIgnoreCase);

        // Chip counts describe the whole server, like the design, so they ignore the search box and the chosen chip.
        AllChipText = Strings.Filter_All.Fmt(_allContainers.Count);
        RunningChipText = Strings.Filter_Running.Fmt(_allContainers.Count(c => c.StateKind == ContainerStateKind.Running));
        StoppedChipText = Strings.Filter_Stopped.Fmt(_allContainers.Count(c => c.StateKind is ContainerStateKind.Stopped or ContainerStateKind.Failed));
        AttentionChipText = Strings.Filter_Attention.Fmt(_allContainers.Count(c => c.StateKind is ContainerStateKind.Restarting or ContainerStateKind.Failed));

        var visible = _allContainers.Where(Matches).Where(c => Filter switch
        {
            ContainerFilterKind.Running => c.StateKind == ContainerStateKind.Running,
            ContainerFilterKind.Stopped => c.StateKind is ContainerStateKind.Stopped or ContainerStateKind.Failed,
            ContainerFilterKind.Attention => c.StateKind is ContainerStateKind.Restarting or ContainerStateKind.Failed,
            _ => true,
        });

        _selectedIds.IntersectWith(_allContainers.Select(c => c.Id));

        Groups.Clear();
        foreach (var g in visible
                     .GroupBy(c => c.Project)
                     .OrderBy(g => g.Key.Length == 0)
                     .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var standalone = g.Key.Length == 0;
            Groups.Add(new ContainerGroup(
                standalone ? Strings.Group_Standalone : g.Key,
                standalone,
                g.Select(c => new ContainerRow(c, _selectedIds.Contains(c.Id), OnSelectionChanged))));
        }

        SelectedCount = Groups.SelectMany(x => x.Rows).Count(r => r.IsSelected);
        HasNoContainers = Groups.Count == 0;
        FooterContainers = Strings.Footer_Containers.Fmt(_allContainers.Count, _allContainers.Count(c => c.IsRunning));
        RebuildAlerts();
    }

    private void RebuildAlerts()
    {
        Alerts.Clear();
        foreach (var c in _allContainers.Where(c => c.StateKind == ContainerStateKind.Restarting))
            Alerts.Add(new AlertItem(false, Strings.Alert_Restarting.Fmt(c.Name), "", "", Pages.Containers));

        foreach (var c in _allContainers.Where(c => c.StateKind == ContainerStateKind.Failed && c.Compat == Compat.Mismatch))
            Alerts.Add(new AlertItem(true, Strings.Alert_CantStart.Fmt(c.Name),
                Strings.Alert_CantStartDetail.Fmt(WindowsBuild.ParseBuild(c.ImageOsVersion), Engine?.HostBuild),
                Strings.Alert_FixHyperV, Pages.Images));
    }

    [RelayCommand]
    private void OpenAlertTarget(AlertItem? alert)
    {
        if (alert is not null) SelectedTab = alert.TargetTab;
    }

    private bool CanActOnSelection() => HasSelection && IsConnected;

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private Task StartSelectedAsync() => RunOn(SelectedItems().Where(c => !c.IsRunning), id => _docker.StartContainerAsync(id));

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private Task StopSelectedAsync() => RunOn(SelectedItems().Where(c => c.IsRunning), id => _docker.StopContainerAsync(id));

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private Task RestartSelectedAsync() => RunOn(SelectedItems(), id => _docker.RestartContainerAsync(id));

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void AskDelete()
    {
        DeleteConfirmText = Strings.Containers_ConfirmDelete.Fmt(SelectedCount);
        ShowDeleteConfirm = true;
    }

    [RelayCommand]
    private void CancelDelete() => ShowDeleteConfirm = false;

    // Not forced: the engine refuses to remove a running container, which is the safe default.
    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        ShowDeleteConfirm = false;
        await RunOn(SelectedItems(), id => _docker.RemoveContainerAsync(id, force: false));
    }

    [RelayCommand]
    private Task StartGroupAsync(ContainerGroup? group) =>
        RunOn(group?.Rows.Select(r => r.Item).Where(c => !c.IsRunning) ?? [], id => _docker.StartContainerAsync(id));

    [RelayCommand]
    private Task StopGroupAsync(ContainerGroup? group) =>
        RunOn(group?.Rows.Select(r => r.Item).Where(c => c.IsRunning) ?? [], id => _docker.StopContainerAsync(id));

    private async Task RunOn(IEnumerable<ContainerItem> containers, Func<string, Task> action)
    {
        var targets = containers.ToList(); // snapshot: the lists are rebuilt after each action
        if (targets.Count == 0) return;
        await Guard(async () =>
        {
            foreach (var c in targets) await action(c.Id);
            await LoadAllAsync();
        });
    }

    // ---- Images -----------------------------------------------------------------------------------------------

    public ObservableCollection<ImageItem> Images { get; } = [];

    [ObservableProperty] public partial bool HasNoImages { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImageDetail), nameof(ImageDetailTitle), nameof(ImageDetailText), nameof(ImageDetailIsBad), nameof(ImageDetailIsGood), nameof(HasSelectedImage))]
    public partial ImageItem? SelectedImage { get; set; }

    /// <summary>The explanatory banner: this host's build and the rule for process isolation.</summary>
    public string ImagesBanner => Engine?.HostBuild is { } build ? Strings.Images_HostBanner.Fmt(build) : "";
    public bool HasImagesBanner => Engine?.HostBuild is not null;

    public bool HasSelectedImage => SelectedImage is not null;
    public bool HasImageDetail => SelectedImage is { HasRuns: true };
    public string ImageDetailTitle => SelectedImage?.FullName ?? "";
    public bool ImageDetailIsBad => SelectedImage is { Runs: ImageRuns.NeedsHyperV or ImageRuns.Unsupported };
    public bool ImageDetailIsGood => HasImageDetail && !ImageDetailIsBad;

    public string ImageDetailText => SelectedImage?.AdviceText(Engine?.HostBuild) ?? "";

    private void RebuildImages()
    {
        var term = SearchText?.Trim() ?? "";
        var visible = _allImages.Where(i =>
            term.Length == 0
            || i.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || i.UsedBy.Contains(term, StringComparison.OrdinalIgnoreCase)
            || i.ShortId.StartsWith(term, StringComparison.OrdinalIgnoreCase)).ToList();

        var selectedId = SelectedImage?.Id;
        var selectedTag = SelectedImage?.Tag;
        Images.Clear();
        foreach (var i in visible) Images.Add(i);
        SelectedImage = Images.FirstOrDefault(i => i.Id == selectedId && i.Tag == selectedTag);
        HasNoImages = Images.Count == 0;
    }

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

    // ---- Engine, host chip, status bar ------------------------------------------------------------------------

    public string HostVersion { get; }

    public string ReadinessSubtitle => Strings.Readiness_Subtitle.Fmt(HostVersion);

    /// <summary>Address of another server's engine. Empty = the engine on this server.</summary>
    [ObservableProperty] public partial string Endpoint { get; set; } = "";

    /// <summary>The endpoint box is advanced UI: hidden unless the user chose to connect to another server.</summary>
    [ObservableProperty] public partial bool ShowEndpoint { get; set; }

    [ObservableProperty] public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartSelectedCommand), nameof(StopSelectedCommand), nameof(RestartSelectedCommand), nameof(AskDeleteCommand))]
    public partial bool IsConnected { get; set; }

    [ObservableProperty] public partial string StatusText { get; set; } = Strings.Status_NotConnected;
    [ObservableProperty] public partial string? ErrorMessage { get; set; }

    /// <summary>True when the engine refused the connection and DockWhale is not elevated: the banner then offers a restart as administrator.</summary>
    [ObservableProperty] public partial bool NeedsAdmin { get; set; }

    partial void OnErrorMessageChanged(string? value)
    {
        if (value is null) NeedsAdmin = false;
    }

    private string DescribeConnectError(Exception ex)
    {
        var elevated = Elevation.IsAdministrator();
        NeedsAdmin = AccessDeniedErrors.OffersRestart(ex, elevated);
        return AccessDeniedErrors.Describe(ex, elevated) ?? Strings.Error_ConnectFailed.Fmt(ex.Message);
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        if (Elevation.RestartElevated()) AppShutdown.Now();   // the new copy is already starting; this one closes
    }
    [ObservableProperty] public partial EngineInfo? Engine { get; set; }

    /// <summary>Host chip, name part: the server's own name, or "This server" until we know it.</summary>
    public string HostName => Engine is { HostName.Length: > 0 } e ? e.HostName : Strings.Host_ThisServer;

    /// <summary>Host chip, detail part: "Windows Server 2022 · build 20348.2762".</summary>
    public string HostSummary => Engine?.HostSummary ?? Strings.Status_NotConnected;

    /// <summary>Top bar, right: "Engine running · 28.1" or "Engine stopped".</summary>
    public string EngineStatusLine => IsConnected && Engine is not null
        ? Strings.Engine_StatusRunning.Fmt(Engine.ShortVersion)
        : Strings.Engine_Stopped;

    /// <summary>Footer line: "Engine 28.1.1, data root D:\docker".</summary>
    public string FooterEngine => Engine is null ? "" : Strings.Footer_Engine.Fmt(Engine.Version, Engine.DataRoot);

    /// <summary>Where we are connected, in plain words. Never shows how the local engine is reached.</summary>
    public string ConnectionText => IsConnected
        ? Strings.StatusBar_Connection.Fmt(UserText.DescribeEndpoint(_docker.Endpoint))
        : Strings.Status_NotConnected;

    partial void OnIsConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(EngineStatusLine));
        OnPropertyChanged(nameof(ConnectionText));
    }

    // Engine details for the Settings page. Never null, because the engine is null until we connect and the
    // (hidden) panel would otherwise bind through a null value.
    public string EngineVersion => Engine?.Version ?? "";
    public string EngineApiVersion => Engine?.ApiVersion ?? "";
    public string EngineOsText => Engine?.OperatingSystem ?? "";
    public string EngineIsolation => Engine?.Isolation ?? "";
    public string EngineContainersSummary => Engine?.ContainersSummary ?? "";
    public string EngineImageCount => Engine?.Images.ToString() ?? "";

    partial void OnEngineChanged(EngineInfo? value)
    {
        OnPropertyChanged(nameof(EngineVersion));
        OnPropertyChanged(nameof(EngineApiVersion));
        OnPropertyChanged(nameof(EngineOsText));
        OnPropertyChanged(nameof(EngineIsolation));
        OnPropertyChanged(nameof(EngineContainersSummary));
        OnPropertyChanged(nameof(EngineImageCount));
        Networks.SwarmActive = value?.SwarmActive == true;
        OnPropertyChanged(nameof(HostName));
        OnPropertyChanged(nameof(HostSummary));
        OnPropertyChanged(nameof(EngineStatusLine));
        OnPropertyChanged(nameof(FooterEngine));
        OnPropertyChanged(nameof(ImagesBanner));
        OnPropertyChanged(nameof(HasImagesBanner));
        OnPropertyChanged(nameof(HealthTitle));
        OnPropertyChanged(nameof(ImageDetailText));
    }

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

    // ---- Health -----------------------------------------------------------------------------------------------

    public ObservableCollection<ReadinessCheck> Checks { get; } = [];

    public bool HasProblems => Checks.Any(c => c.Status == CheckStatus.Error);
    public string HealthTitle => Strings.Health_Title.Fmt(HostName);
    public string HealthSummary => Strings.Health_Passed.Fmt(Checks.Count(c => c.IsOk), Checks.Count);

    // ---- Appearance -------------------------------------------------------------------------------------------

    /// <summary>0 = match Windows, 1 = light, 2 = dark.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark))]
    public partial int ThemeIndex { get; set; }

    public bool IsThemeSystem { get => ThemeIndex == 0; set { if (value) ThemeIndex = 0; } }
    public bool IsThemeLight { get => ThemeIndex == 1; set { if (value) ThemeIndex = 1; } }
    public bool IsThemeDark { get => ThemeIndex == 2; set { if (value) ThemeIndex = 2; } }

    partial void OnThemeIndexChanged(int value)
    {
        ApplyTheme();
        _settings.Theme = value switch { 1 => "light", 2 => "dark", _ => "system" };
        _settings.Save();
    }

    private void ApplyTheme()
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = ThemeIndex switch { 1 => ThemeVariant.Light, 2 => ThemeVariant.Dark, _ => ThemeVariant.Default };
    }

    // ---- Startup and connection -------------------------------------------------------------------------------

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
        EngineRemoval.RefreshAsync().SafeFireAndForget(continueOnCapturedContext: true);   // a new engine may now be ours to remove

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
        SelectedTab = Pages.Stacks;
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
        OnPropertyChanged(nameof(HealthSummary));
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
                if (SelectedTab == Pages.Logs) Logs.Activate(); // the page was open before we (re)connected
            }
            catch
            {
                StopLiveUpdates();
                IsConnected = false;
                Engine = null;
                _allContainers = [];
                _allImages = [];
                RebuildContainers();
                RebuildImages();
                Volumes.Clear();
                Networks.Clear();
                Logs.Clear();
                CloseDetail();
                StatusText = Strings.Status_NotConnected;
                throw;
            }
        }, describeError: DescribeConnectError);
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
        changes = changes.ObserveOnUi(_uiContext);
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
        _allImages = await _docker.ListImagesAsync(_allContainers);
        RebuildContainers();
        RebuildImages();
        await LoadActivePageDataAsync(); // keeps an open Volumes/Networks page live too
        Logs.SyncStreams();              // follows newly started containers while the Logs page is open
        SyncDetail();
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
