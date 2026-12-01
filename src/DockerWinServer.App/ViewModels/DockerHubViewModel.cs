using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>
/// Search Docker Hub, look at an image's tags (and whether each can run on this server), and pull one.
/// Pulling is handed to the callback so it uses the normal pull panel: progress, sign-in and error messages.
/// <para>
/// All Docker Hub work runs on the thread pool through Rx and only the results come back to the UI thread, so the
/// window never waits for the network. <c>Switch</c> cancels an older request when a newer one starts.
/// </para>
/// </summary>
public sealed partial class DockerHubViewModel : ViewModelBase, IDisposable
{
    private readonly Func<int?> _hostBuild;
    private readonly Action<string> _pullIt;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly CompositeDisposable _subscriptions = [];

    // A request goes into a subject; the pipeline below runs it on the thread pool and hands the outcome to the UI thread.
    private readonly Subject<string?> _searches = new();
    private readonly Subject<(HubRepository Repository, int Page)?> _tagRequests = new();

    private readonly List<HubTag> _allTags = [];
    private int _tagPage;

    private sealed record SearchOutcome(HubPage<HubRepository>? Page, string? Error);

    private sealed record TagOutcome(HubRepository Repository, int Page, HubPage<HubTag>? Result, string? Error);

    public DockerHubViewModel(DockerHubClient hub, Func<int?> hostBuild, Action<string> pullIt)
    {
        _hostBuild = hostBuild;
        _pullIt = pullIt;

        IObservable<T> ToUi<T>(IObservable<T> source) => _ui is null ? source : source.ObserveOn(_ui);

        // Search: a null request means "cancel". Each new request replaces the one still running.
        var searchOutcomes = _searches
            .Select(query => query is null
                ? Observable.Empty<SearchOutcome>()
                : Observable.FromAsync(ct => hub.SearchAsync(query, 1, ct))
                    .Select(page => new SearchOutcome(page, null))
                    .Catch((Exception ex) => Observable.Return(new SearchOutcome(null, UserText.Sanitize(ex.Message))))
                    .SubscribeOn(TaskPoolScheduler.Default))
            .Switch();
        _subscriptions.Add(ToUi(searchOutcomes).Subscribe(OnSearchOutcome));

        var tagOutcomes = _tagRequests
            .Select(request => request is not { } r
                ? Observable.Empty<TagOutcome>()
                : Observable.FromAsync(ct => hub.GetTagsAsync(r.Repository, r.Page, ct))
                    .Select(result => new TagOutcome(r.Repository, r.Page, result, null))
                    .Catch((Exception ex) => Observable.Return(new TagOutcome(r.Repository, r.Page, null, UserText.Sanitize(ex.Message))))
                    .SubscribeOn(TaskPoolScheduler.Default))
            .Switch();
        _subscriptions.Add(ToUi(tagOutcomes).Subscribe(OnTagOutcome));
    }

    public ObservableCollection<HubRepoRow> Results { get; } = [];
    public ObservableCollection<HubTagRow> Tags { get; } = [];

    // The lists change in place, so the "has any" flags are re-announced after each rebuild.
    private void AnnounceLists()
    {
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(HasTags));
    }

    // ---- Search -----------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsSearching { get; set; }

    public bool CanEdit => !IsSearching;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus), nameof(StatusShowsBad), nameof(StatusShowsInfo))]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusShowsBad), nameof(StatusShowsInfo))]
    public partial bool StatusIsBad { get; set; }

    public bool HasStatus => StatusText.Length > 0;
    public bool StatusShowsBad => HasStatus && StatusIsBad;
    public bool StatusShowsInfo => HasStatus && !StatusIsBad;

    private bool CanSearch() => !IsSearching && Query.Trim().Length > 0;

    /// <summary>Starts a search and returns at once; the result arrives on the UI thread when Docker Hub answers.</summary>
    [RelayCommand(CanExecute = nameof(CanSearch))]
    private void Search()
    {
        IsSearching = true;
        Selected = null;
        Results.Clear();
        AnnounceLists();
        StatusIsBad = false;
        StatusText = Strings.Hub_Searching;
        _searches.OnNext(Query);
    }

    private void OnSearchOutcome(SearchOutcome outcome)
    {
        IsSearching = false;
        if (outcome.Page is { } page)
        {
            foreach (var r in page.Items) Results.Add(new HubRepoRow(r));
            AnnounceLists();
            StatusIsBad = false;
            StatusText = page.Items.Count == 0 ? Strings.Hub_NoResults : Strings.Hub_Results.Fmt(page.Total.ToString("N0"));
        }
        else
        {
            StatusIsBad = true;
            StatusText = outcome.Error ?? "";
        }
    }

    // ---- Tags of the selected image ---------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTags), nameof(TagsTitle))]
    public partial HubRepoRow? Selected { get; set; }

    public bool ShowTags => Selected is not null;
    public bool HasResults => Results.Count > 0;
    public bool HasTags => Tags.Count > 0;
    public string TagsTitle => Selected is { } s ? Strings.Hub_TagsTitle.Fmt(s.Name) : "";

    partial void OnSelectedChanged(HubRepoRow? value)
    {
        _allTags.Clear();
        _tagPage = 0;
        Tags.Clear();
        IsLoadingTags = false;
        HasMoreTags = false;
        TagsError = "";
        RefreshTagMessages();

        if (value is null) _tagRequests.OnNext(null);   // cancels a request still in flight
        else RequestTags(1);
    }

    /// <summary>With the box ticked, only tags that can run on this server are listed (when the server's Windows build is known).</summary>
    [ObservableProperty] public partial bool OnlyRunnable { get; set; } = true;

    partial void OnOnlyRunnableChanged(bool value) => Rebuild();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    public partial bool IsLoadingTags { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    public partial bool HasMoreTags { get; set; }

    public bool CanLoadMore => HasMoreTags && !IsLoadingTags;

    [ObservableProperty] public partial bool ShowNoTags { get; set; }
    [ObservableProperty] public partial bool ShowNoRunnable { get; set; }
    [ObservableProperty] public partial string TagsError { get; set; } = "";
    public bool HasTagsError => TagsError.Length > 0;

    partial void OnTagsErrorChanged(string value) => OnPropertyChanged(nameof(HasTagsError));

    [RelayCommand]
    private void LoadMore()
    {
        if (CanLoadMore) RequestTags(_tagPage + 1);
    }

    private void RequestTags(int page)
    {
        if (Selected is not { } repo) return;
        IsLoadingTags = true;
        TagsError = "";
        _tagRequests.OnNext((repo.Repository, page));
    }

    private void OnTagOutcome(TagOutcome outcome)
    {
        // An answer for an image that is no longer the selected one is dropped.
        if (Selected is not { } current || current.Repository != outcome.Repository) return;

        IsLoadingTags = false;
        if (outcome.Result is { } result)
        {
            _tagPage = outcome.Page;
            _allTags.AddRange(result.Items);
            HasMoreTags = result.HasMore;
            Rebuild();
        }
        else
        {
            TagsError = outcome.Error ?? "";
        }
    }

    private void Rebuild()
    {
        var build = _hostBuild();
        Tags.Clear();
        foreach (var tag in _allTags)
        {
            var row = new HubTagRow(tag, HubCompatibility.Evaluate(tag, build), build is not null);
            if (OnlyRunnable && build is not null && !(row.IsRunsHere || row.IsNeedsHyperV)) continue;
            Tags.Add(row);
        }
        RefreshTagMessages();
    }

    private void RefreshTagMessages()
    {
        ShowNoTags = Selected is not null && !IsLoadingTags && _tagPage > 0 && _allTags.Count == 0;
        ShowNoRunnable = Selected is not null && _allTags.Count > 0 && Tags.Count == 0;
        OnPropertyChanged(nameof(HasTags));
    }

    // ---- Pull -------------------------------------------------------------------------------------------------

    [RelayCommand]
    private void PullTag(HubTagRow? row)
    {
        if (row is null || Selected is not { } repo) return;
        _pullIt($"{repo.Name}:{row.Name}");
    }

    public void Dispose()
    {
        _subscriptions.Dispose();
        _searches.Dispose();
        _tagRequests.Dispose();
    }
}
