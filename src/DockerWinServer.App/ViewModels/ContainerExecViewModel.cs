using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>The Exec tab: run one command at a time in cmd or PowerShell inside the container.</summary>
public sealed partial class ContainerExecViewModel(DockerService docker, Func<ContainerItem> container, Func<string> workingDir) : ViewModelBase
{
    public ObservableCollection<TranscriptEntry> Transcript { get; } = [];
    public IReadOnlyList<QuickCommand> QuickCommands => ShellCommands.Quick;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCmd), nameof(IsPowerShell))]
    public partial ShellKind Shell { get; set; }

    public bool IsCmd => Shell == ShellKind.Cmd;
    public bool IsPowerShell => Shell == ShellKind.PowerShell;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial string Command { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial bool HasTranscript { get; set; }

    public string InfoText => Strings.Exec_Info.Fmt(container().Name);
    public bool CanRunHere => container().IsRunning;
    public bool ShowNotRunning => !container().IsRunning;
    public bool ShowRestartingNote => container().StateKind == ContainerStateKind.Restarting;

    /// <summary>The container changed (state, name): refresh what depends on it.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(InfoText));
        OnPropertyChanged(nameof(CanRunHere));
        OnPropertyChanged(nameof(ShowNotRunning));
        OnPropertyChanged(nameof(ShowRestartingNote));
        RunCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand] private void UseCmd() => Shell = ShellKind.Cmd;
    [RelayCommand] private void UsePowerShell() => Shell = ShellKind.PowerShell;

    [RelayCommand]
    private void UseQuick(QuickCommand quick)
    {
        Shell = quick.Shell;
        Command = quick.Command;
    }

    [RelayCommand]
    private void Clear()
    {
        Transcript.Clear();
        HasTranscript = false;
    }

    private bool CanRun() => !IsBusy && Command.Trim().Length > 0 && container().IsRunning;

    // ---- Interactive session ----------------------------------------------------------------------------------

    private const int SessionTextCap = 200_000;

    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private TerminalSession? _session;
    private IDisposable? _sessionOutput;

    /// <summary>Everything the open session has printed, plus the lines typed into it.</summary>
    [ObservableProperty] public partial string SessionText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionStatus), nameof(IsOneShot))]
    public partial bool IsSessionOpen { get; set; }

    [ObservableProperty] public partial bool HasSessionEnded { get; set; }

    public bool IsOneShot => !IsSessionOpen;
    public string SessionStatus => IsSessionOpen ? Strings.Exec_SessionOpen : "";
    public string SessionEndedText => Strings.Exec_SessionEnded;

    [RelayCommand]
    private async Task StartSessionAsync()
    {
        if (IsSessionOpen || !container().IsRunning) return;
        try
        {
            var session = await docker.OpenTerminalAsync(container().Id, Shell, workingDir());
            _session = session;
            SessionText = "";
            HasSessionEnded = false;
            IsSessionOpen = true;
            var output = session.Output;
            _sessionOutput = (_ui is null ? output : output.ObserveOn(_ui)).Subscribe(AppendSession, _ => EndSession(), EndSession);
        }
        catch (Exception ex)
        {
            Add(new TranscriptEntry(">", Strings.Exec_Session, UserText.Sanitize(ex.Message), "", true));
        }
        RunCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void EndSessionNow() => EndSession();

    private void AppendSession(string text)
    {
        var all = SessionText + text;
        SessionText = all.Length > SessionTextCap ? all[^SessionTextCap..] : all;
    }

    private void EndSession()
    {
        if (!IsSessionOpen) return;
        _sessionOutput?.Dispose();
        _sessionOutput = null;
        _session?.Dispose();
        _session = null;
        IsSessionOpen = false;
        HasSessionEnded = true;
        RunCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Closes the session when the page is left or the container goes away.</summary>
    public void Close() => EndSession();

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        var text = Command.Trim();

        if (IsSessionOpen && _session is { } session)
        {
            // The typed line is echoed here because the shell, reading from a pipe, does not echo it back.
            AppendSession("> " + text + "\n");
            Command = "";
            try { await session.SendLineAsync(text); }
            catch { EndSession(); }
            return;
        }

        var shell = Shell;
        var prompt = shell == ShellKind.PowerShell ? "PS>" : ">";
        IsBusy = true;
        try
        {
            var result = await docker.ExecAsync(container().Id, ShellCommands.Build(shell, text), workingDir() is { Length: > 0 } wd ? wd : null);
            Add(new TranscriptEntry(prompt, text, result.Combined, result.Succeeded ? "" : Strings.Exec_ExitCode.Fmt(result.ExitCode), !result.Succeeded));
            Command = "";
        }
        catch (Exception ex)
        {
            Add(new TranscriptEntry(prompt, text, UserText.Sanitize(ex.Message), "", true));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Appends an entry (also used to show sample transcripts).</summary>
    public void Add(TranscriptEntry entry)
    {
        Transcript.Add(entry);
        HasTranscript = true;
    }
}
