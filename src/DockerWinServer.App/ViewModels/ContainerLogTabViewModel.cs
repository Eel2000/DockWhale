using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>The Logs tab of one container: level chips, search (plain or regex), timestamps, and follow/pause.</summary>
public sealed partial class ContainerLogTabViewModel : ViewModelBase, IDisposable
{
    private const int BufferCap = 5000;
    private const int VisibleCap = 800;

    private readonly DockerService _docker;
    private readonly Func<ContainerItem> _container;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly List<LogLine> _buffer = [];
    private IDisposable? _subscription;
    private bool _ended;   // the engine closed the stream (the container stopped)
    private Func<LogLine, bool> _predicate = _ => true;

    public ContainerLogTabViewModel(DockerService docker, Func<ContainerItem> container)
    {
        _docker = docker;
        _container = container;
        MatchText = "";
    }

    /// <summary>Raised after lines were added or the buffer was reset, so "why did this exit?" can re-read the log.</summary>
    public event Action? BufferChanged;

    public IReadOnlyList<LogLine> Buffer => _buffer;
    public ObservableCollection<LogLine> Lines { get; } = [];

    // ---- Filters ----------------------------------------------------------------------------------------------

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool UseRegex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLevelAll), nameof(IsLevelWarnings), nameof(IsLevelErrors))]
    public partial LogLevelFilter Level { get; set; }

    [ObservableProperty] public partial bool ShowTimestamps { get; set; } = true;
    [ObservableProperty] public partial bool HasNoLines { get; set; } = true;
    [ObservableProperty] public partial bool HasPatternError { get; set; }
    [ObservableProperty] public partial string MatchText { get; set; }
    [ObservableProperty] public partial bool HasMatchText { get; set; }

    public bool IsLevelAll => Level == LogLevelFilter.All;
    public bool IsLevelWarnings => Level == LogLevelFilter.Warnings;
    public bool IsLevelErrors => Level == LogLevelFilter.Errors;

    partial void OnSearchChanged(string value) => Rebuild();
    partial void OnUseRegexChanged(bool value) => Rebuild();
    partial void OnLevelChanged(LogLevelFilter value) => Rebuild();

    [RelayCommand] private void ShowAll() => Level = LogLevelFilter.All;
    [RelayCommand] private void ShowWarnings() => Level = LogLevelFilter.Warnings;
    [RelayCommand] private void ShowErrors() => Level = LogLevelFilter.Errors;
    [RelayCommand] private void ToggleRegex() => UseRegex = !UseRegex;
    [RelayCommand] private void ToggleTimestamps() => ShowTimestamps = !ShowTimestamps;

    // ---- Follow -----------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FollowText), nameof(FollowHint))]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewLines), nameof(JumpText))]
    public partial int NewLines { get; set; }

    public bool HasNewLines => IsPaused && NewLines > 0;
    public string JumpText => Strings.CLogs_JumpToLatest.Fmt(NewLines);
    public string FollowText => IsPaused ? Strings.Logs_Resume : Strings.Logs_Pause;
    public string FollowHint => IsPaused ? Strings.CLogs_FollowPaused : Strings.CLogs_Following;

    partial void OnIsPausedChanged(bool value)
    {
        if (!value) { NewLines = 0; Rebuild(); }
        else OnPropertyChanged(nameof(HasNewLines));
    }

    [RelayCommand] private void TogglePause() => IsPaused = !IsPaused;
    [RelayCommand] private void JumpToLatest() => IsPaused = false;

    // ---- Data -------------------------------------------------------------------------------------------------

    /// <summary>Adds log lines (from the stream, or directly from a test or a render).</summary>
    public void AddLines(IEnumerable<LogLine> lines)
    {
        var added = lines.ToList();
        if (added.Count == 0) return;

        _buffer.AddRange(added);
        if (_buffer.Count > BufferCap) _buffer.RemoveRange(0, _buffer.Count - BufferCap);

        var matching = added.Where(_predicate).ToList();
        if (IsPaused)
        {
            NewLines += matching.Count;
        }
        else if (matching.Count > 0)
        {
            foreach (var l in matching) Lines.Add(l);
            while (Lines.Count > VisibleCap) Lines.RemoveAt(0);
            HasNoLines = false;
            UpdateMatchText();
        }

        BufferChanged?.Invoke();
    }

    private void Rebuild()
    {
        var (predicate, valid) = ContainerLogFilter.Create(Search.Trim(), UseRegex, Level);
        _predicate = predicate;
        HasPatternError = !valid;

        var visible = _buffer.Where(_predicate).TakeLast(VisibleCap).ToList();
        Lines.Clear();
        foreach (var l in visible) Lines.Add(l);
        HasNoLines = Lines.Count == 0;
        UpdateMatchText();
    }

    private void UpdateMatchText()
    {
        var searching = Search.Trim().Length > 0 && !HasPatternError;
        HasMatchText = searching || HasPatternError;
        MatchText = HasPatternError ? Strings.CLogs_BadPattern : searching ? Strings.CLogs_Matches.Fmt(_buffer.Count(_predicate)) : "";
    }

    // ---- Lifecycle --------------------------------------------------------------------------------------------

    public void Activate()
    {
        var c = _container();

        // Still following: nothing to do. The stream ended (the container stopped): keep the lines shown until
        // the container runs again, then follow it afresh.
        if (_subscription is not null && !_ended) return;
        if (_ended && !c.IsRunning) return;
        _subscription?.Dispose();
        _ended = false;

        // The stream starts with the last lines again, so start from an empty buffer rather than duplicating them.
        _buffer.Clear();
        Lines.Clear();
        NewLines = 0;
        HasNoLines = true;
        Rebuild();
        BufferChanged?.Invoke();

        var batches = _docker.Logs(c.Id, c.Name, tail: 300)
            .Catch(Observable.Empty<LogLine>())
            .Buffer(TimeSpan.FromMilliseconds(250))
            .Where(b => b.Count > 0);
        _subscription = (_ui is null ? batches : batches.ObserveOn(_ui)).Subscribe(AddLines, () => _ended = true);
    }

    public void Deactivate()
    {
        _subscription?.Dispose();
        _subscription = null;
        _ended = false;
    }

    public void Dispose() => Deactivate();
}
