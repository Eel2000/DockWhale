using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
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

/// <summary>The Stacks tab: detects/installs Docker Compose, lists stacks, deploys and takes them down.</summary>
public partial class ComposeViewModel : ViewModelBase
{
    public const string InstallArgument = "--install-compose";
    private const int MaxOutputLines = 1000;

    private readonly Func<string> _endpoint;
    private readonly Func<Task> _afterChange;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    /// <param name="endpoint">Current engine endpoint, passed to the compose CLI as DOCKER_HOST when non-default.</param>
    /// <param name="afterChange">Called after a deploy/down so the rest of the UI can refresh.</param>
    public ComposeViewModel(Func<string> endpoint, Func<Task> afterChange)
    {
        _endpoint = endpoint;
        _afterChange = afterChange;
    }

    public ObservableCollection<StackItem> Stacks { get; } = [];
    public ObservableCollection<string> Output { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Available), nameof(Missing), nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(DeployCommand), nameof(DownCommand), nameof(InstallCommand))]
    public partial ComposeInfo? Info { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownCommand))]
    public partial StackItem? SelectedStack { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeployCommand), nameof(DownCommand), nameof(InstallCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string? Error { get; set; }

    [ObservableProperty] public partial bool HasNoStacks { get; set; } = true;

    public bool Available => Info?.Available == true;
    public bool Missing => Info is { Available: false };

    public string StatusText => Info switch
    {
        null => Strings.Compose_Status_Checking,
        { Available: true } i => Strings.Compose_Status_Version.Fmt(i.Version),
        _ => Strings.Compose_Status_Missing,
    };

    public async Task DetectAsync() => Info = await ComposeDetector.DetectAsync();

    [RelayCommand]
    public async Task ReloadAsync()
    {
        if (!Available || NewService() is not { } service) { Stacks.Clear(); HasNoStacks = true; return; }
        try
        {
            var list = await service.ListAsync();
            var selected = SelectedStack?.Name;
            Stacks.Clear();
            foreach (var s in list) Stacks.Add(s);
            SelectedStack = Stacks.FirstOrDefault(s => s.Name == selected);
            HasNoStacks = Stacks.Count == 0;
            Error = null;
        }
        catch (Exception ex)
        {
            Error = UserText.Sanitize(ex.Message);
        }
    }

    private bool CanDeploy() => Available && !IsBusy;
    private bool CanDown(StackItem? stack) => Available && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanDeploy))]
    private async Task DeployAsync()
    {
        var file = await PickComposeFileAsync();
        if (file is null || NewService() is not { } service) return;
        await RunStreamAsync($"docker compose up -d  ({file})", service.Up(file));
    }

    [RelayCommand(CanExecute = nameof(CanDown))]
    private async Task DownAsync(StackItem? stack)
    {
        if (stack is null || NewService() is not { } service) return;
        await RunStreamAsync($"docker compose down  ({stack.Name})", service.Down(stack.Name));
    }

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (!Elevation.IsAdministrator())
        {
            Append(Strings.Compose_Elevating);
            if (Elevation.RestartElevated(InstallArgument))
                (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            else
                Error = Strings.Compose_ElevationDeclined;
            return;
        }

        IsBusy = true;
        Error = null;
        Output.Clear();
        try
        {
            var progress = new Progress<SetupProgress>(p => { if (p.Percent is null) Append(p.Message); });
            var result = await new ComposeInstaller().InstallAsync(progress);
            Append((result.Success ? Strings.Common_LineSuccess : Strings.Common_LineFailure).Fmt(result.Message));
            if (!result.Success) Error = UserText.Sanitize(result.Message);
            await DetectAsync();
            await ReloadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanInstall() => Missing && !IsBusy;

    /// <summary>Shows live command output (Rx), then refreshes stacks and the rest of the UI when it ends.</summary>
    private async Task RunStreamAsync(string title, IObservable<string> stream)
    {
        IsBusy = true;
        Error = null;
        Output.Clear();
        Append("$ " + title);
        try
        {
            var onUi = _ui is null ? stream : stream.ObserveOn(_ui);
            await onUi.Do(Append).LastOrDefaultAsync();
            Append(Strings.Common_LineDone);
        }
        catch (Exception ex)
        {
            Append(Strings.Common_LineFailure.Fmt(ex.Message));
            Error = UserText.Sanitize(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
        await ReloadAsync();
        await _afterChange();
    }

    private void Append(string line)
    {
        Output.Add(UserText.Sanitize(line)); // raw CLI output can contain the engine's pipe path
        while (Output.Count > MaxOutputLines) Output.RemoveAt(0);
    }

    private ComposeService? NewService() =>
        EngineDetector.FindDockerCli() is { } cli ? new ComposeService(cli, _endpoint()) : null;

    private static async Task<string?> PickComposeFileAsync()
    {
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (window is null) return null;

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Compose_PickTitle,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(Strings.Compose_PickFilter) { Patterns = ["*.yml", "*.yaml"] },
                FilePickerFileTypes.All,
            ],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
