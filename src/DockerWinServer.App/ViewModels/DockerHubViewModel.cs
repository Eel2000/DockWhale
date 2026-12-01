using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AsyncAwaitBestPractices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>
/// Search Docker Hub, look at an image's tags (and whether each can run on this server), and pull one.
/// Pulling is handed to <paramref name="pullIt"/> so it uses the normal pull panel: progress, sign-in and error messages.
/// </summary>
public sealed partial class DockerHubViewModel(DockerHubClient hub, Func<int?> hostBuild, Action<string> pullIt) : ViewModelBase
{
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _tagsCts;
    private readonly List<HubTag> _allTags = [];
    private int _tagPage;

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

    [RelayCommand(CanExecute = nameof(CanSearch))]
    private async Task SearchAsync()
    {
        _searchCts?.Cancel();
        using var cts = _searchCts = new CancellationTokenSource();
        IsSearching = true;
        Selected = null;
        Results.Clear();
        AnnounceLists();
        StatusIsBad = false;
        StatusText = Strings.Hub_Searching;
        try
        {
            var page = await hub.SearchAsync(Query, ct: cts.Token);
            foreach (var r in page.Items) Results.Add(new HubRepoRow(r));
            AnnounceLists();
            StatusIsBad = false;
            StatusText = page.Items.Count == 0 ? Strings.Hub_NoResults : Strings.Hub_Results.Fmt(page.Total.ToString("N0"));
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer search.
        }
        catch (Exception ex)
        {
            StatusIsBad = true;
            StatusText = UserText.Sanitize(ex.Message);
        }
        finally
        {
            IsSearching = false;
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
        _tagsCts?.Cancel();
        _allTags.Clear();
        _tagPage = 0;
        Tags.Clear();
        RefreshTagMessages();
        if (value is not null) LoadTagsAsync().SafeFireAndForget(continueOnCapturedContext: true);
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
    private Task LoadMoreAsync() => LoadTagsAsync();

    private async Task LoadTagsAsync()
    {
        if (Selected is not { } repo || IsLoadingTags) return;
        _tagsCts?.Cancel();
        using var cts = _tagsCts = new CancellationTokenSource();
        IsLoadingTags = true;
        TagsError = "";
        try
        {
            var page = await hub.GetTagsAsync(repo.Repository, _tagPage + 1, cts.Token);
            _tagPage++;
            _allTags.AddRange(page.Items);
            HasMoreTags = page.HasMore;
            Rebuild();
        }
        catch (OperationCanceledException)
        {
            // Another image was selected meanwhile.
        }
        catch (Exception ex)
        {
            TagsError = UserText.Sanitize(ex.Message);
        }
        finally
        {
            IsLoadingTags = false;
        }
    }

    private void Rebuild()
    {
        var build = hostBuild();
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
        pullIt($"{repo.Name}:{row.Name}");
    }
}
