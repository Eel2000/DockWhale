using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>One command and what it printed, as shown in the transcript.</summary>
public sealed record TranscriptEntry(string Prompt, string Command, string Output, string ExitText, bool Failed)
{
    public bool HasOutput => Output.Length > 0;
    public bool HasExitText => ExitText.Length > 0;
}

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

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        var text = Command.Trim();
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
