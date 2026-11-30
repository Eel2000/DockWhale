using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>A project filter chip on the Logs screen.</summary>
public sealed record ProjectChip(string Name, bool Active);

/// <summary>
/// The Logs &amp; Events screen: one merged, live log across every running container, plus the host event timeline
/// and restart-loop detection. Streams only run while the page is open.
/// </summary>
public sealed partial class LogsViewModel : ViewModelBase, IDisposable
{
    private const int BufferCap = 5000;   // lines kept in memory
    private const int VisibleCap = 600;   // lines shown at once
    private const int EventCap = 50;
    private static readonly TimeSpan LoopWindow = TimeSpan.FromMinutes(15);

    private readonly DockerService _docker;
    private readonly Func<IReadOnlyList<ContainerItem>> _containers;
    private readonly Func<bool> _isConnected;
    private readonly Func<Func<Task>, Task> _run;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    // Many log streams write at once; Subject.Synchronize makes OnNext safe from all of them.
    private readonly ISubject<LogLine> _incoming = Subject.Synchronize(new Subject<LogLine>());
    private readonly Dictionary<string, IDisposable> _streams = [];
    private readonly List<LogLine> _buffer = [];
    private readonly List<(string Container, DateTime Time)> _failures = [];
    private IDisposable? _pipeline;
    private IDisposable? _eventSubscription;
    private bool _active;

    public LogsViewModel(DockerService docker, Func<IReadOnlyList<ContainerItem>> containers, Func<bool> isConnected, Func<Func<Task>, Task> run)
    {
        _docker = docker;
        _containers = containers;
        _isConnected = isConnected;
        _run = run;
        StreamingText = Strings.Logs_Streaming.Fmt(0);
    }

    public ObservableCollection<LogLine> Lines { get; } = [];
    public ObservableCollection<HostEvent> Events { get; } = [];
    public ObservableCollection<ProjectChip> ProjectChips { get; } = [];

    // ---- Filters ----------------------------------------------------------------------------------------------

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool ErrorsOnly { get; set; }
    [ObservableProperty] public partial bool Last15 { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllScope), nameof(HasContainerScope))]
    public partial string? ScopeProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllScope), nameof(HasContainerScope))]
    public partial string? ScopeContainer { get; set; }

    public bool IsAllScope => ScopeProject is null && ScopeContainer is null;
    public bool HasContainerScope => ScopeContainer is not null;

    partial void OnSearchChanged(string value) => Rebuild();
    partial void OnErrorsOnlyChanged(bool value) => Rebuild();
    partial void OnLast15Changed(bool value) => Rebuild();
    partial void OnScopeProjectChanged(string? value) { RebuildChips(); Rebuild(); }
    partial void OnScopeContainerChanged(string? value) { RebuildChips(); Rebuild(); }

    [RelayCommand]
    private void SetScopeAll()
    {
        ScopeProject = null;
        ScopeContainer = null;
    }

    [RelayCommand]
    private void SetScopeProject(string? project)
    {
        ScopeContainer = null;
        ScopeProject = project;
    }

    [RelayCommand]
    private void ToggleErrorsOnly() => ErrorsOnly = !ErrorsOnly;

    [RelayCommand]
    private void ToggleLast15() => Last15 = !Last15;

    // ---- Pause ------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseText))]
    public partial bool IsPaused { get; set; }

    public string PauseText => IsPaused ? Strings.Logs_Resume : Strings.Logs_Pause;

    [ObservableProperty] public partial string StreamingText { get; set; }
    [ObservableProperty] public partial bool HasNoLines { get; set; } = true;

    [RelayCommand]
    private void TogglePause()
    {
        IsPaused = !IsPaused;
        if (!IsPaused) Rebuild(); // catch up with everything that arrived while paused
    }

    // ---- Restart loop and events -----------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoop), nameof(LoopText))]
    public partial RestartLoopInfo? Loop { get; set; }

    public bool HasLoop => Loop is not null;
    public string LoopText => Loop is { } l ? Strings.Logs_Loop_Text.Fmt(l.Container, l.Count, l.Minutes) : "";

    [ObservableProperty] public partial bool HasNoEvents { get; set; } = true;

    /// <summary>"See why": narrow the log to the looping container and its errors.</summary>
    [RelayCommand]
    private void SeeWhy()
    {
        if (Loop is not { } loop) return;
        ScopeProject = null;
        ScopeContainer = loop.Container;
        ErrorsOnly = true;
        if (IsPaused) IsPaused = false;
        Rebuild();
    }

    private void ReevaluateLoop() => Loop = RestartLoop.Detect(_failures, DateTime.UtcNow, LoopWindow);

    // ---- Lifecycle --------------------------------------------------------------------------------------------

    /// <summary>Starts following logs and events. Called when the page opens.</summary>
    public void Activate()
    {
        if (_active || !_isConnected()) return;
        _active = true;

        var batches = _incoming.Buffer(TimeSpan.FromMilliseconds(250)).Where(b => b.Count > 0);
        _pipeline = (_ui is null ? batches : batches.ObserveOn(_ui)).Subscribe(OnBatch);

        var events = _docker.HostEventStream();
        _eventSubscription = (_ui is null ? events : events.ObserveOn(_ui)).Subscribe(OnHostEvent);

        SyncStreams();
        _ = LoadHistoryAsync();
    }

    /// <summary>Stops every stream. Called when the page closes or the connection drops.</summary>
    public void Deactivate()
    {
        if (!_active) return;
        _active = false;
        _pipeline?.Dispose();
        _eventSubscription?.Dispose();
        _pipeline = _eventSubscription = null;
        foreach (var s in _streams.Values) s.Dispose();
        _streams.Clear();
    }

    /// <summary>Follows newly started containers and drops finished ones. Called whenever the container list changes.</summary>
    public void SyncStreams()
    {
        if (!_active) return;
        var running = _containers().Where(c => c.IsRunning).ToDictionary(c => c.Id);

        foreach (var id in _streams.Keys.Where(id => !running.ContainsKey(id)).ToList())
        {
            _streams[id].Dispose();
            _streams.Remove(id);
        }

        foreach (var c in running.Values.Where(c => !_streams.ContainsKey(c.Id)))
        {
            // A failing stream (container gone, engine hiccup) must not take the merged log down with it.
            _streams[c.Id] = _docker.Logs(c.Id, c.Name)
                .Catch(Observable.Empty<LogLine>())
                .Subscribe(_incoming.OnNext);
        }

        StreamingText = Strings.Logs_Streaming.Fmt(_streams.Count);
        RebuildChips();
    }

    /// <summary>Forgets everything (the connection was lost or changed).</summary>
    public void Clear()
    {
        Deactivate();
        _buffer.Clear();
        _failures.Clear();
        Lines.Clear();
        Events.Clear();
        HasNoLines = true;
        HasNoEvents = true;
        Loop = null;
        StreamingText = Strings.Logs_Streaming.Fmt(0);
    }

    public void Dispose() => Deactivate();

    private async Task LoadHistoryAsync()
    {
        try
        {
            var history = await _docker.GetRecentEventsAsync();
            Events.Clear();
            foreach (var e in history.Take(EventCap)) Events.Add(e);
            HasNoEvents = Events.Count == 0;

            _failures.Clear();
            _failures.AddRange(history.Where(e => e.IsBad && e.ExitCode != 0).Select(e => (e.Container, e.Time)));
            ReevaluateLoop();
        }
        catch
        {
            // Event history is a nicety; live events and logs still work without it.
        }
    }

    // ---- Incoming data ----------------------------------------------------------------------------------------

    private void OnHostEvent(HostEvent e)
    {
        Events.Insert(0, e);
        while (Events.Count > EventCap) Events.RemoveAt(Events.Count - 1);
        HasNoEvents = false;

        if (e.IsBad && e.ExitCode != 0)
        {
            _failures.Add((e.Container, e.Time));
            ReevaluateLoop();
        }
    }

    private void OnBatch(IList<LogLine> batch)
    {
        _buffer.AddRange(batch);
        if (_buffer.Count > BufferCap) _buffer.RemoveRange(0, _buffer.Count - BufferCap);
        if (IsPaused) return;

        var options = Options();
        var matching = batch.Where(l => LogFilter.Matches(l, options)).OrderBy(l => l.Time).ToList();
        if (matching.Count == 0) return;

        // Lines normally arrive in time order and are simply appended; the first catch-up from several containers
        // is not, so fall back to a sorted rebuild.
        if (Lines.Count == 0 || matching[0].Time >= Lines[^1].Time)
        {
            foreach (var l in matching) Lines.Add(l);
            while (Lines.Count > VisibleCap) Lines.RemoveAt(0);
            HasNoLines = false;
        }
        else
        {
            Rebuild();
        }
    }

    private LogFilterOptions Options()
    {
        IReadOnlySet<string>? scope = null;
        if (ScopeContainer is { } container)
            scope = new HashSet<string> { container };
        else if (ScopeProject is { } project)
            scope = _containers().Where(c => c.Project == project).Select(c => c.Name).ToHashSet();

        return new LogFilterOptions(
            Search.Trim(),
            ErrorsOnly,
            Last15 ? DateTime.UtcNow.AddMinutes(-15) : null,
            scope);
    }

    private void Rebuild()
    {
        var options = Options();
        var visible = _buffer.Where(l => LogFilter.Matches(l, options)).OrderBy(l => l.Time).TakeLast(VisibleCap).ToList();

        Lines.Clear();
        foreach (var l in visible) Lines.Add(l);
        HasNoLines = Lines.Count == 0;
    }

    private void RebuildChips()
    {
        ProjectChips.Clear();
        foreach (var p in _containers().Select(c => c.Project).Where(p => p.Length > 0).Distinct().Order(StringComparer.OrdinalIgnoreCase))
            ProjectChips.Add(new ProjectChip(p, ScopeContainer is null && string.Equals(ScopeProject, p, StringComparison.Ordinal)));
    }

    // ---- Export -----------------------------------------------------------------------------------------------

    [RelayCommand]
    private Task ExportAsync() => _run(async () =>
    {
        var path = await PickSavePathAsync();
        if (path is null) return;
        var text = string.Join(Environment.NewLine, Lines.Select(l => $"{l.Time:O}\t{l.Container}\t{l.SeverityText}\t{l.Message}"));
        await File.WriteAllTextAsync(path, text);
    });

    private static async Task<string?> PickSavePathAsync()
    {
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (window is null) return null;

        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.Logs_ExportTitle,
            SuggestedFileName = $"logs-{DateTime.Now:yyyyMMdd-HHmm}.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType(Strings.Logs_ExportFilter) { Patterns = ["*.txt"] }],
        });
        return file?.TryGetLocalPath();
    }
}
