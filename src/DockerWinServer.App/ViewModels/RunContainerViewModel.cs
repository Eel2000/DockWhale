using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docker.DotNet.Models;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>The "Run a container" form on the Containers page.</summary>
public sealed partial class RunContainerViewModel(DockerService docker, Func<Task> reload, RegistryStore? registries = null) : ViewModelBase
{
    public IReadOnlyList<string> RestartChoices { get; } =
        [Strings.Restart_No, Strings.Restart_Always, Strings.Restart_UnlessStopped, Strings.Restart_OnFailure];

    public IReadOnlyList<string> IsolationChoices { get; } =
        [Strings.Run_IsolationDefault, Strings.Isolation_Process, Strings.Isolation_HyperV];

    [ObservableProperty] public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial string Image { get; set; } = "";

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Ports { get; set; } = "";
    [ObservableProperty] public partial string Volumes { get; set; } = "";
    [ObservableProperty] public partial string Env { get; set; } = "";
    [ObservableProperty] public partial string Network { get; set; } = "";
    [ObservableProperty] public partial int RestartIndex { get; set; }
    [ObservableProperty] public partial int IsolationIndex { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsRunning { get; set; }

    public bool CanEdit => !IsRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(ResultShowsBad), nameof(ResultIsGood))]
    public partial string ResultText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultShowsBad), nameof(ResultIsGood))]
    public partial bool ResultIsBad { get; set; }

    public bool HasResult => ResultText.Length > 0;
    public bool ResultShowsBad => HasResult && ResultIsBad;
    public bool ResultIsGood => HasResult && !ResultIsBad;

    /// <summary>Opens the form, optionally with an image already filled in (from the Images page).</summary>
    public void Open(string? image = null)
    {
        if (IsRunning) return;
        if (!string.IsNullOrEmpty(image)) Image = image;
        ResultText = "";
        IsOpen = true;
    }

    [RelayCommand]
    private void Toggle()
    {
        if (IsRunning) return;
        if (IsOpen) IsOpen = false;
        else Open();
    }

    private bool CanRun() => !IsRunning && Image.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        var restart = (RestartMode)RestartIndex;
        var isolation = (IsolationMode)IsolationIndex;
        var (spec, errors) = RunSpecParser.Parse(Image, Name, Ports, Volumes, Env, restart, isolation, Network);
        if (spec is null)
        {
            ResultIsBad = true;
            ResultText = string.Join(Environment.NewLine, errors);
            return;
        }

        IsRunning = true;
        ResultIsBad = false;
        ResultText = Strings.Run_Working;
        try
        {
            // Like Docker Desktop: an image that is not on this server yet is pulled first.
            if (!await docker.ImageExistsAsync(spec.Image) && ImageReference.Parse(spec.Image) is { } reference)
                await PullFirstAsync(reference);

            var id = await docker.RunContainerAsync(spec);
            await reload();
            ResultIsBad = false;
            ResultText = Strings.Run_Done.Fmt(spec.Name.Length > 0 ? spec.Name : id[..Math.Min(12, id.Length)]);
            ResetFields();
        }
        catch (Exception ex)
        {
            ResultIsBad = true;
            ResultText = Strings.Run_Failed.Fmt(RunErrors.Describe(ex.Message));
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>Pulls the image with the saved registry sign-in, showing how many layers are done.</summary>
    private async Task PullFirstAsync(ImageReference reference)
    {
        ResultText = Strings.Run_Pulling.Fmt(reference.Display);
        var layers = new PullProgress();
        var progress = new Progress<JSONMessage>(m =>
        {
            layers.Apply(m);
            if (layers.LayerCount > 0)
                ResultText = Strings.Run_PullingProgress.Fmt(reference.Display, layers.DoneCount, layers.LayerCount);
        });
        await docker.PullImageAsync(reference, progress, registries?.Find(RegistryNames.ServerFor(reference.Repository)));
    }

    private void ResetFields()
    {
        Image = Name = Ports = Volumes = Env = Network = "";
        RestartIndex = IsolationIndex = 0;
    }
}
