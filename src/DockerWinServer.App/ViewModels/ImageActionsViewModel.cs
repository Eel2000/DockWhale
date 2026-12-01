using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docker.DotNet.Models;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>Image housekeeping on the Images page: tag, push, build from a folder, remove, remove unused.</summary>
public sealed partial class ImageActionsViewModel(DockerService docker, RegistryStore registries, Func<ImageItem?> selected, Func<Task> reload) : ViewModelBase
{
    private const int LogCap = 6000;

    private CancellationTokenSource? _cts;

    // ---- Which form is open -----------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTagOpen), nameof(IsBuildOpen), nameof(IsPruneOpen), nameof(HasPanel))]
    public partial ImagePanel Panel { get; set; }

    public bool IsTagOpen => Panel == ImagePanel.Tag;
    public bool IsBuildOpen => Panel == ImagePanel.Build;
    public bool IsPruneOpen => Panel == ImagePanel.PruneAsk;
    public bool HasPanel => Panel != ImagePanel.None;

    [RelayCommand] private void ClosePanel() { if (!IsBusy) Panel = ImagePanel.None; }

    // ---- Busy and result --------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsBusy { get; set; }

    public bool CanEdit => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus), nameof(StatusShowsBad), nameof(StatusShowsGood))]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusShowsBad), nameof(StatusShowsGood))]
    public partial bool StatusIsBad { get; set; }

    public bool HasStatus => StatusText.Length > 0;
    public bool StatusShowsBad => HasStatus && StatusIsBad;
    public bool StatusShowsGood => HasStatus && !StatusIsBad;

    /// <summary>The last lines of build or push output.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLog))]
    public partial string Log { get; set; } = "";

    public bool HasLog => Log.Length > 0;

    [RelayCommand] private void Cancel() => _cts?.Cancel();

    private void Say(string text, bool bad = false)
    {
        StatusIsBad = bad;
        StatusText = text;
    }

    private void AppendLog(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var all = Log + (Log.Length > 0 ? "\n" : "") + text.TrimEnd();
        Log = all.Length > LogCap ? all[^LogCap..] : all;
    }

    /// <summary>Runs one action with a cancel token and a busy flag; failures become a message, never a crash.</summary>
    private async Task Work(string startText, Func<CancellationToken, Task> action, Func<Exception, string> failed)
    {
        using var cts = _cts = new CancellationTokenSource();
        IsBusy = true;
        Log = "";
        Say(startText);
        try
        {
            await action(cts.Token);
        }
        catch (OperationCanceledException)
        {
            Say(Strings.Pull_Cancelled, bad: true);
        }
        catch (Exception ex)
        {
            Say(failed(ex), bad: true);
        }
        finally
        {
            IsBusy = false;
            _cts = null;
        }
    }

    // ---- Tag --------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyTagCommand))]
    public partial string NewName { get; set; } = "";

    public string TagTitle => Strings.Images_TagTitle.Fmt(selected()?.FullName ?? "");

    [RelayCommand]
    private void OpenTag()
    {
        if (selected() is null || IsBusy) return;
        NewName = "";
        Panel = ImagePanel.Tag;
        OnPropertyChanged(nameof(TagTitle));
    }

    private bool CanApplyTag() => !IsBusy && NewName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanApplyTag))]
    private async Task ApplyTagAsync()
    {
        if (selected() is not { } image) return;
        if (ImageReference.Parse(NewName) is not { } target)
        {
            Say(Strings.Images_InvalidName, bad: true);
            return;
        }

        await Work(Strings.Images_Working, async ct =>
        {
            await docker.TagImageAsync(image.Id, target, ct);
            await reload();
            Panel = ImagePanel.None;
            Say(Strings.Images_TagDone.Fmt(target.Display));
        }, ex => Strings.Images_TagFailed.Fmt(NewName, UserText.Sanitize(ex.Message)));
    }

    // ---- Push -------------------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task PushAsync()
    {
        if (selected() is not { } image || IsBusy) return;
        if (ImageReference.Parse(image.FullName) is not { } reference)
        {
            Say(Strings.Images_InvalidName, bad: true);
            return;
        }

        var server = RegistryNames.ServerFor(reference.Repository);
        var login = registries.Find(server);
        if (login is null)
        {
            Say(Strings.Images_PushNeedsLogin.Fmt(RegistryNames.Display(server)), bad: true);
            return;
        }

        var progress = new Progress<JSONMessage>(m => AppendLog(m.Status is { Length: > 0 } s ? $"{s} {m.ID}".Trim() : null));
        await Work(Strings.Images_Pushing.Fmt(reference.Display), async ct =>
        {
            await docker.PushImageAsync(reference, login, progress, ct);
            Say(Strings.Images_Pushed.Fmt(reference.Display));
        }, ex => Strings.Images_PushFailed.Fmt(reference.Display, PullErrors.Describe(ex.Message)));
    }

    // ---- Build ------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BuildFolderText))]
    [NotifyCanExecuteChangedFor(nameof(StartBuildCommand))]
    public partial string BuildFolder { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartBuildCommand))]
    public partial string BuildName { get; set; } = "";

    [ObservableProperty] public partial string BuildArgs { get; set; } = "";
    [ObservableProperty] public partial string BuildTarget { get; set; } = "";
    [ObservableProperty] public partial bool BuildNoCache { get; set; }

    public string BuildFolderText => BuildFolder.Length > 0 ? BuildFolder : Strings.Images_BuildNoFolder;

    [RelayCommand]
    private void OpenBuild()
    {
        if (IsBusy) return;
        Panel = ImagePanel.Build;
        Log = "";
    }

    [RelayCommand]
    private async Task PickFolderAsync()
    {
        if (await FilePickers.FolderAsync(Strings.Images_BuildPick) is { } folder) BuildFolder = folder;
    }

    private bool CanBuild() => !IsBusy && BuildFolder.Length > 0 && BuildName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private async Task StartBuildAsync()
    {
        if (!File.Exists(Path.Combine(BuildFolder, "Dockerfile")))
        {
            Say(Strings.Images_BuildNoDockerfile, bad: true);
            return;
        }
        if (ImageReference.Parse(BuildName) is not { } tag)
        {
            Say(Strings.Images_InvalidName, bad: true);
            return;
        }

        var (args, argErrors) = BuildArgsParser.Parse(BuildArgs);
        if (argErrors.Count > 0)
        {
            Say(string.Join(Environment.NewLine, argErrors), bad: true);
            return;
        }
        if (!BuildArgsParser.IsValidStage(BuildTarget))
        {
            Say(Strings.Images_Err_BuildTarget, bad: true);
            return;
        }

        var options = new BuildOptions(tag, args, BuildTarget.Trim(), BuildNoCache);
        var progress = new Progress<JSONMessage>(m => AppendLog(m.Stream ?? m.Status));
        await Work(Strings.Images_Building.Fmt(tag.Display), async ct =>
        {
            await docker.BuildImageAsync(BuildFolder, options, progress, ct);
            await reload();
            Say(Strings.Images_Built.Fmt(tag.Display));
        }, ex => Strings.Images_BuildFailed.Fmt(tag.Display, PullErrors.Describe(ex.Message)));
    }

    // ---- Remove and prune -------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task RemoveAsync()
    {
        if (selected() is not { } image || IsBusy) return;
        await Work(Strings.Images_Working, async ct =>
        {
            await docker.RemoveImageAsync(image.Id, force: false, ct);
            await reload();
            Say(Strings.Images_Removed.Fmt(image.FullName));
        }, ex => Strings.Images_RemoveFailed.Fmt(image.FullName, UserText.Sanitize(ex.Message)));
    }

    [RelayCommand]
    private void AskPrune()
    {
        if (!IsBusy) Panel = ImagePanel.PruneAsk;
    }

    [RelayCommand]
    private async Task ConfirmPruneAsync()
    {
        Panel = ImagePanel.None;
        await Work(Strings.Images_Working, async ct =>
        {
            var (count, bytes) = await docker.PruneImagesAsync(all: true, ct);
            await reload();
            Say(count == 0 ? Strings.Images_PruneNone : Strings.Images_PruneDone.Fmt(count, ImageItem.FormatSize(bytes)));
        }, ex => UserText.Sanitize(ex.Message));
    }
}
