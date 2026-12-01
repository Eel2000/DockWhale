using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>The Stats tab: live CPU, memory and network charts. History only exists while the app is open.</summary>
public sealed partial class ContainerStatsViewModel(DockerService docker, Func<ContainerItem> container, Func<ContainerInfo?> info) : ViewModelBase, IDisposable
{
    private const int MaxSamples = 3600;

    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly List<StatsSample> _samples = [];
    private IDisposable? _subscription;
    private bool _ended;   // the engine closed the stream (the container stopped)

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRange5), nameof(IsRange60))]
    public partial int RangeMinutes { get; set; } = 5;

    public bool IsRange5 => RangeMinutes == 5;
    public bool IsRange60 => RangeMinutes == 60;

    partial void OnRangeMinutesChanged(int value) => Publish();

    [RelayCommand] private void SetRange5() => RangeMinutes = 5;
    [RelayCommand] private void SetRange60() => RangeMinutes = 60;

    // Chart series. A new list per sample, so the chart control sees a property change.
    [ObservableProperty] public partial IReadOnlyList<double> CpuValues { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<double> MemoryValues { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<double> NetworkValues { get; set; } = [];
    [ObservableProperty] public partial double MemoryMax { get; set; } = 1;
    [ObservableProperty] public partial double NetworkMax { get; set; } = 1;

    [ObservableProperty] public partial bool HasSamples { get; set; }
    [ObservableProperty] public partial string CpuNow { get; set; } = "";
    [ObservableProperty] public partial string MemoryNow { get; set; } = "";
    [ObservableProperty] public partial string NetworkNow { get; set; } = "";
    [ObservableProperty] public partial string MemoryLimitText { get; set; } = "";
    [ObservableProperty] public partial bool HasMemoryLimit { get; set; }
    [ObservableProperty] public partial string CpuCardText { get; set; } = "";
    [ObservableProperty] public partial string MemoryCardText { get; set; } = "";
    [ObservableProperty] public partial string RestartsText { get; set; } = "";
    [ObservableProperty] public partial string UptimeText { get; set; } = "";
    [ObservableProperty] public partial string RangeStartText { get; set; } = "";

    public bool CanRunHere => container().IsRunning;
    public bool ShowNotRunning => !container().IsRunning;
    public bool ShowWaiting => container().IsRunning && !HasSamples;

    public void Refresh()
    {
        OnPropertyChanged(nameof(CanRunHere));
        OnPropertyChanged(nameof(ShowNotRunning));
        OnPropertyChanged(nameof(ShowWaiting));
        PublishCard();
    }

    partial void OnHasSamplesChanged(bool value) => OnPropertyChanged(nameof(ShowWaiting));

    /// <summary>Adds one reading (from the stream, or directly from a test or a render).</summary>
    public void AddSample(StatsSample sample)
    {
        _samples.Add(sample);
        if (_samples.Count > MaxSamples) _samples.RemoveAt(0);
        Publish();
    }

    private void Publish()
    {
        if (_samples.Count == 0) return;

        var last = _samples[^1];
        var since = last.Time - TimeSpan.FromMinutes(RangeMinutes);
        var window = _samples.Where(s => s.Time >= since).ToList();

        CpuValues = window.Select(s => s.CpuPercent).ToList();
        MemoryValues = window.Select(s => (double)s.MemoryBytes).ToList();
        NetworkValues = window.Select(s => s.NetworkBytesPerSecond).ToList();

        MemoryMax = last.MemoryLimitBytes > 0 ? last.MemoryLimitBytes : Math.Max(1, window.Max(s => s.MemoryBytes) * 1.25);
        NetworkMax = Math.Max(1, window.Max(s => s.NetworkBytesPerSecond) * 1.25);

        HasSamples = true;
        CpuNow = Strings.Stats_Now.Fmt($"{last.CpuPercent:0}%");
        MemoryNow = Strings.Stats_Now.Fmt(ImageItem.FormatSize(last.MemoryBytes));
        NetworkNow = Strings.Stats_Now.Fmt(Strings.Stats_PerSecond.Fmt(ImageItem.FormatSize((long)last.NetworkBytesPerSecond)));

        HasMemoryLimit = last.MemoryLimitBytes > 0;
        MemoryLimitText = HasMemoryLimit ? Strings.Stats_Limit.Fmt(ImageItem.FormatSize(last.MemoryLimitBytes)) : "";
        RangeStartText = Strings.Stats_MinutesAgo.Fmt(RangeMinutes);

        CpuCardText = Strings.Stats_CpuOfCores.Fmt($"{last.CpuPercent:0}%", last.Cores);
        MemoryCardText = last.MemoryLimitBytes > 0
            ? Strings.Stats_MemoryOf.Fmt(ImageItem.FormatSize(last.MemoryBytes), ImageItem.FormatSize(last.MemoryLimitBytes))
            : ImageItem.FormatSize(last.MemoryBytes);
        PublishCard();
    }

    private void PublishCard()
    {
        var restarts = info()?.RestartCount ?? 0;
        RestartsText = restarts > 0 ? Strings.Stats_RestartedTimes.Fmt(restarts) : "";
        UptimeText = container().UptimeText;
    }

    // ---- Lifecycle --------------------------------------------------------------------------------------------

    public void Activate()
    {
        // A stream the engine ended (the container stopped) is replaced once the container runs again.
        if ((_subscription is not null && !_ended) || !container().IsRunning) return;
        _subscription?.Dispose();
        _ended = false;
        var stream = docker.Stats(container().Id).Catch(Observable.Empty<StatsSample>());
        _subscription = (_ui is null ? stream : stream.ObserveOn(_ui)).Subscribe(AddSample, () => _ended = true);
    }

    public void Deactivate()
    {
        _subscription?.Dispose();
        _subscription = null;
        _ended = false;
    }

    public void Dispose() => Deactivate();
}
