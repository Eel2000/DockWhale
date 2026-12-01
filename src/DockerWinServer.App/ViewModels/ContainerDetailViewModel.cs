using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>An environment variable row. Secret-looking values stay masked until the user reveals them.</summary>
public sealed partial class EnvRow(EnvVariable variable) : ObservableObject
{
    public string Name { get; } = variable.Name;
    public bool IsSecret { get; } = variable.IsSecret;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayValue), nameof(ButtonText))]
    public partial bool IsRevealed { get; set; }

    public string DisplayValue => IsSecret && !IsRevealed ? ContainerInspector.MaskedValue : variable.Value;
    public string ButtonText => IsRevealed ? Strings.Inspect_Hide : Strings.Inspect_Reveal;

    [RelayCommand]
    private void Toggle() => IsRevealed = !IsRevealed;
}

/// <summary>A bar in the "Runs" chart: how long one run lasted, relative to the longest.</summary>
public sealed record RunBar(ContainerRun Run, double Percent)
{
    /// <summary>Pixels: the longest run fills most of the 340-wide card.</summary>
    public double BarWidth => Percent * 2.6;
    public string Label => Run.Label;
    public string StartText => Run.StartText;
    public bool Failed => Run.Failed;
}

/// <summary>
/// One container's page: header actions plus Logs, Events, Inspect, Exec, Files and Stats tabs. Streams (logs, events,
/// stats) run only for the open tab and stop when the page is left.
/// </summary>
public sealed partial class ContainerDetailViewModel : ViewModelBase, IDisposable
{
    public const int LogsTab = 0, EventsTab = 1, InspectTab = 2, ExecTab = 3, FilesTab = 4, StatsTab = 5;

    private const int EventCap = 200;

    private readonly DockerService _docker;
    private readonly Func<Func<Task>, Task> _run;
    private readonly Action _close;
    private readonly Func<Task> _reloadAll;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly List<HostEvent> _events = [];
    private IDisposable? _eventSubscription;
    private bool _active;
    private string _lastStateKey = "";

    public ContainerDetailViewModel(DockerService docker, ContainerItem container, Func<Func<Task>, Task> run, Action close, Func<Task> reloadAll)
    {
        _docker = docker;
        Container = container;
        _run = run;
        _close = close;
        _reloadAll = reloadAll;

        Logs = new ContainerLogTabViewModel(docker, () => Container);
        Exec = new ContainerExecViewModel(docker, () => Container, () => Info?.WorkingDir ?? "");
        Files = new ContainerFilesViewModel(docker, () => Container, () => Info?.WorkingDir ?? "", run);
        Stats = new ContainerStatsViewModel(docker, () => Container, () => Info);

        // The "why did this exit?" answer quotes the last error in the log, so it follows the log buffer too.
        Logs.BufferChanged += RecomputeWhy;
    }

    public ContainerLogTabViewModel Logs { get; }
    public ContainerExecViewModel Exec { get; }
    public ContainerFilesViewModel Files { get; }
    public ContainerStatsViewModel Stats { get; }

    // ---- Header -----------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProject), nameof(CanOpenBrowser), nameof(IsRunning), nameof(IsNotRunning))]
    public partial ContainerItem Container { get; set; }

    public bool HasProject => Container.Project.Length > 0;
    public bool IsRunning => Container.IsRunning;
    public bool IsNotRunning => !Container.IsRunning;

    private int? FirstPublishedPort =>
        Regex.Match(Container.Ports, @"^\s*(\d+)\s*→") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    /// <summary>"Open in browser" only makes sense for a local engine with a published port: the port is on that machine.</summary>
    public bool CanOpenBrowser => Container.IsRunning && FirstPublishedPort is not null && UserText.IsLocalEndpoint(_docker.Endpoint);

    [RelayCommand] private void Close() => _close();

    [RelayCommand]
    private void OpenInBrowser()
    {
        if (FirstPublishedPort is { } port)
            Process.Start(new ProcessStartInfo($"http://localhost:{port}") { UseShellExecute = true });
    }

    [RelayCommand]
    private Task StartAsync() => ChangeState(() => _docker.StartContainerAsync(Container.Id));

    [RelayCommand]
    private Task StopAsync() => ChangeState(() => _docker.StopContainerAsync(Container.Id));

    [RelayCommand]
    private Task RestartAsync() => ChangeState(() => _docker.RestartContainerAsync(Container.Id));

    private Task ChangeState(Func<Task> action) => _run(async () =>
    {
        await action();
        await _reloadAll();
    });

    // ---- Tabs -------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTabLogs), nameof(IsTabEvents), nameof(IsTabInspect), nameof(IsTabExec), nameof(IsTabFiles), nameof(IsTabStats))]
    public partial int SelectedTab { get; set; }

    public bool IsTabLogs => SelectedTab == LogsTab;
    public bool IsTabEvents => SelectedTab == EventsTab;
    public bool IsTabInspect => SelectedTab == InspectTab;
    public bool IsTabExec => SelectedTab == ExecTab;
    public bool IsTabFiles => SelectedTab == FilesTab;
    public bool IsTabStats => SelectedTab == StatsTab;

    [RelayCommand]
    private void SelectTab(string tab) => SelectedTab = int.Parse(tab, System.Globalization.CultureInfo.InvariantCulture);

    partial void OnSelectedTabChanged(int value) => ActivateTab();

    private void ActivateTab()
    {
        // Only the visible tab keeps a live connection open.
        if (_active && IsTabLogs) Logs.Activate(); else Logs.Deactivate();
        if (_active && IsTabStats) Stats.Activate(); else Stats.Deactivate();
        if (_active && IsTabFiles) Files.Activate();
    }

    // ---- Events, runs and "why did this exit?" ----------------------------------------------------------------

    public ObservableCollection<HostEvent> Timeline { get; } = [];
    public ObservableCollection<ContainerEventRow> EventRows { get; } = [];
    public ObservableCollection<RunBar> RunBars { get; } = [];

    [ObservableProperty] public partial bool HasNoRuns { get; set; } = true;
    [ObservableProperty] public partial bool HasNoEvents { get; set; } = true;

    [ObservableProperty] public partial bool HasLoop { get; set; }
    [ObservableProperty] public partial string LoopText { get; set; } = "";

    [ObservableProperty] public partial bool HasWhy { get; set; }
    [ObservableProperty] public partial string WhyText { get; set; } = Strings.Why_None;
    [ObservableProperty] public partial bool HasWhyError { get; set; }
    [ObservableProperty] public partial string WhyError { get; set; } = "";

    [ObservableProperty] public partial string HealthText { get; set; } = Strings.Health_NoCheck;

    /// <summary>Feeds events for this container (history plus live) and recomputes runs, the event table and the exit explanation.</summary>
    public void SetEvents(IEnumerable<HostEvent> events)
    {
        _events.Clear();
        _events.AddRange(events.Where(e => e.Container == Container.Name));
        Recompute();
    }

    private void OnLiveEvent(HostEvent e)
    {
        if (e.Container != Container.Name) return;
        _events.Add(e);
        if (_events.Count > EventCap) _events.RemoveAt(0);
        Recompute();
    }

    private void Recompute()
    {
        var now = DateTime.UtcNow;
        var runs = ContainerRuns.From(_events, now);

        var longest = Math.Max(1, runs.Count == 0 ? 1 : runs.Max(r => r.Duration.TotalSeconds));
        RunBars.Clear();
        foreach (var run in runs.TakeLast(8).Reverse())   // newest first, like the mockup's "Run 1" at the top
            RunBars.Add(new RunBar(run, Math.Max(3, run.Duration.TotalSeconds / longest * 100)));
        HasNoRuns = RunBars.Count == 0;

        if (ContainerRuns.Loop(runs, now) is { } loop)
        {
            HasLoop = true;
            LoopText = Strings.Runs_Loop.Fmt(loop.Count, loop.ExitCode, loop.Minutes, loop.MaxSeconds);
        }
        else
        {
            HasLoop = false;
        }

        EventRows.Clear();
        foreach (var row in ContainerRuns.Describe(_events).Take(30)) EventRows.Add(row);
        HasNoEvents = EventRows.Count == 0;

        Timeline.Clear();
        foreach (var e in _events.OrderByDescending(e => e.Time).Take(6)) Timeline.Add(e);

        RecomputeWhy();
    }

    /// <summary>Only the exit explanation depends on the log, so a log batch recomputes just this part.</summary>
    private void RecomputeWhy()
    {
        if (ContainerRuns.Explain(_events, Logs.Buffer, DateTime.UtcNow) is { } why)
        {
            HasWhy = true;
            WhyText = why.Summary;
            HasWhyError = why.LastError is not null;
            WhyError = why.LastError is null ? "" : Strings.Why_LastError.Fmt(why.LastError);
        }
        else
        {
            HasWhy = false;
            WhyText = Strings.Why_None;
            HasWhyError = false;
            WhyError = "";
        }
    }

    // ---- Inspect ----------------------------------------------------------------------------------------------

    [ObservableProperty] public partial ContainerInfo? Info { get; set; }
    [ObservableProperty] public partial string RawJson { get; set; } = "";
    [ObservableProperty] public partial bool HasInfo { get; set; }

    public ObservableCollection<MountDisplay> Mounts { get; } = [];
    public ObservableCollection<EnvRow> EnvRows { get; } = [];
    [ObservableProperty] public partial bool HasNoMounts { get; set; } = true;
    [ObservableProperty] public partial bool HasNoEnv { get; set; } = true;

    // Tile values are never null: hidden panels are still bound, and a null in the path logs binding errors.
    public string InfoImage => Info?.Image ?? "";
    public string InfoIsolation => Info?.IsolationText ?? "";
    public string InfoCredential => Info?.CredentialSpecText ?? "";
    public string InfoRestart => Info?.RestartPolicy ?? "";
    public string InfoNetwork => Info is { Network.Length: > 0 } i ? i.Network : Strings.Common_NotAvailable;
    public string InfoCreated => Info?.CreatedText ?? "";

    partial void OnInfoChanged(ContainerInfo? value)
    {
        OnPropertyChanged(nameof(InfoImage));
        OnPropertyChanged(nameof(InfoIsolation));
        OnPropertyChanged(nameof(InfoCredential));
        OnPropertyChanged(nameof(InfoRestart));
        OnPropertyChanged(nameof(InfoNetwork));
        OnPropertyChanged(nameof(InfoCreated));
    }

    /// <summary>Shows inspect data on the Inspect tab (and in the Stats card). Public so it can be fed directly.</summary>
    public void SetInfo(ContainerInfo info, string rawJson)
    {
        Info = info;
        RawJson = rawJson;
        HasInfo = true;

        Mounts.Clear();
        foreach (var m in info.Mounts) Mounts.Add(m);
        HasNoMounts = Mounts.Count == 0;

        // A refresh keeps the values the user chose to reveal.
        var revealed = EnvRows.Where(r => r.IsRevealed).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        EnvRows.Clear();
        foreach (var e in info.Env.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
            EnvRows.Add(new EnvRow(e) { IsRevealed = revealed.Contains(e.Name) });
        HasNoEnv = EnvRows.Count == 0;

        HealthText = info.HasHealthCheck ? Strings.Health_Status.Fmt(info.Health) : Strings.Health_NoCheck;
    }

    [RelayCommand]
    private Task CopyRawJsonAsync() => FilePickers.CopyTextAsync(RawJson);

    // ---- Lifecycle --------------------------------------------------------------------------------------------

    /// <summary>Loads what the tabs need and starts the live feeds. Called when the page opens (and when returning to it).</summary>
    public void Start()
    {
        if (_active) return;
        _active = true;

        var events = _docker.HostEventStream();
        _eventSubscription = (_ui is null ? events : events.ObserveOn(_ui)).Subscribe(OnLiveEvent);

        _ = LoadAsync();
        ActivateTab();
    }

    /// <summary>Stops every live connection (the page was left, or the connection dropped). State is kept.</summary>
    public void Suspend()
    {
        _active = false;
        _eventSubscription?.Dispose();
        _eventSubscription = null;
        Logs.Deactivate();
        Stats.Deactivate();
    }

    private async Task LoadAsync()
    {
        try
        {
            var history = await _docker.GetRecentEventsAsync();
            SetEvents(history);
        }
        catch { /* the event history is a nicety; live events still arrive */ }

        await LoadInspectAsync();
    }

    private async Task LoadInspectAsync()
    {
        try
        {
            var (info, json) = await _docker.InspectContainerDetailsAsync(Container.Id);
            SetInfo(info, json);
        }
        catch { /* the container may have been removed; the list refresh will close this page */ }
    }

    /// <summary>The container list was refreshed: take the new state, and re-inspect if something about it changed.</summary>
    public void Update(ContainerItem fresh)
    {
        Container = fresh;
        Exec.Refresh();
        Files.Refresh();
        Stats.Refresh();
        if (_active) ActivateTab();
        // Status text ("Up 3 minutes") changes as time passes; only the state and the health marker matter here.
        var health = Regex.Match(fresh.Status, @"\((?:health: )?\w+\)$").Value;
        var key = fresh.State + "|" + health;
        if (key == _lastStateKey) return;
        _lastStateKey = key;
        if (_active) _ = LoadInspectAsync();
    }

    public void Dispose()
    {
        Suspend();
        Logs.Dispose();
        Stats.Dispose();
    }
}
