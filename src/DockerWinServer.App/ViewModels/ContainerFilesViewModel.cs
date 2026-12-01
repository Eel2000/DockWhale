using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AsyncAwaitBestPractices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>The Files tab: browse the container's folders, copy files in and out, edit small text files in place.</summary>
public sealed partial class ContainerFilesViewModel(DockerService docker, Func<ContainerItem> container, Func<string> workingDir, Func<Func<Task>, Task> run) : ViewModelBase
{
    private const long MaxEditBytes = 1024 * 1024;

    private bool _loaded;
    private string _original = "";

    public ObservableCollection<DirEntry> Entries { get; } = [];

    [ObservableProperty] public partial string Path { get; set; } = "";
    [ObservableProperty] public partial bool HasNoEntries { get; set; }
    [ObservableProperty] public partial bool CanGoUp { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedFile))]
    public partial DirEntry? SelectedEntry { get; set; }

    public bool HasSelectedFile => SelectedEntry is { IsDirectory: false };

    public bool CanRunHere => container().IsRunning;
    public bool ShowNotRunning => !container().IsRunning;

    public void Refresh()
    {
        OnPropertyChanged(nameof(CanRunHere));
        OnPropertyChanged(nameof(ShowNotRunning));
    }

    /// <summary>Opens the starting folder the first time the tab is shown.</summary>
    public void Activate()
    {
        // _loaded is only set once a listing arrives (ShowListing), so a skipped or failed first load is retried
        // the next time the tab is shown or the container list refreshes.
        if (_loaded || !container().IsRunning) return;
        var start = workingDir() is { Length: > 0 } wd ? wd : @"C:\";
        Navigate(start).SafeFireAndForget();
    }

    /// <summary>Shows a folder listing directly (also used to render sample data).</summary>
    public void ShowListing(string path, System.Collections.Generic.IEnumerable<DirEntry> entries)
    {
        Path = ContainerPath.Normalize(path);
        CanGoUp = !ContainerPath.IsRoot(Path);
        Entries.Clear();
        foreach (var e in entries.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)) Entries.Add(e);
        HasNoEntries = Entries.Count == 0;
        _loaded = true;
    }

    private Task Navigate(string path) => run(async () =>
    {
        var listing = await docker.ListDirectoryAsync(container().Id, path);
        CloseFile();
        ShowListing(path, listing);
    });

    [RelayCommand] private Task GoUp() => Navigate(ContainerPath.Parent(Path));
    [RelayCommand] private Task ReloadFolder() => Navigate(Path);

    [RelayCommand]
    private Task Open(DirEntry entry)
    {
        SelectedEntry = entry;
        return entry.IsDirectory ? Navigate(ContainerPath.Combine(Path, entry.Name)) : OpenFile(entry);
    }

    // ---- Text editor ------------------------------------------------------------------------------------------

    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial string EditingName { get; set; } = "";
    [ObservableProperty] public partial string FileMessage { get; set; } = "";
    [ObservableProperty] public partial bool HasFileMessage { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(RevertCommand))]
    public partial string EditorText { get; set; } = "";

    public bool IsDirty => IsEditing && EditorText != _original;
    public string EditedInText => Strings.Files_EditedIn;

    partial void OnEditorTextChanged(string value) => OnPropertyChanged(nameof(IsDirty));

    /// <summary>Shows a file in the editor (also used to render sample data).</summary>
    public void ShowFile(string name, string text)
    {
        EditingName = name;
        _original = text;
        EditorText = text;
        IsEditing = true;
        HasFileMessage = false;
        OnPropertyChanged(nameof(IsDirty));
    }

    private void CloseFile()
    {
        IsEditing = false;
        HasFileMessage = false;
        EditorText = _original = "";
    }

    private Task OpenFile(DirEntry entry) => run(async () =>
    {
        var path = ContainerPath.Combine(Path, entry.Name);
        var file = await docker.ReadFileAsync(container().Id, path, MaxEditBytes);
        if (file is null || file.TooLarge)
        {
            Message(entry.Name, Strings.Files_TooBig);
        }
        else if (file.Content is { } bytes && TextFiles.TryDecode(bytes, out var text))
        {
            ShowFile(entry.Name, text);
        }
        else
        {
            Message(entry.Name, Strings.Files_NotText);
        }
    });

    private void Message(string name, string text)
    {
        IsEditing = false;
        EditingName = name;
        FileMessage = text;
        HasFileMessage = true;
    }

    [RelayCommand(CanExecute = nameof(IsDirty))]
    private Task Save() => run(async () =>
    {
        var bytes = new System.Text.UTF8Encoding(false).GetBytes(EditorText);
        await docker.WriteFileAsync(container().Id, Path, EditingName, bytes);
        _original = EditorText;
        OnPropertyChanged(nameof(IsDirty));
        SaveCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
    });

    [RelayCommand(CanExecute = nameof(IsDirty))]
    private void Revert() => EditorText = _original;

    // ---- New folder, upload, download -------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateFolderCommand))]
    public partial string NewFolderName { get; set; } = "";

    [ObservableProperty] public partial bool IsNamingFolder { get; set; }

    [RelayCommand] private void StartNewFolder() { NewFolderName = ""; IsNamingFolder = true; }
    [RelayCommand] private void CancelNewFolder() => IsNamingFolder = false;

    [RelayCommand(CanExecute = nameof(CanCreateFolder))]
    private Task CreateFolder() => run(async () =>
    {
        await docker.MakeDirectoryAsync(container().Id, ContainerPath.Combine(Path, NewFolderName.Trim()));
        IsNamingFolder = false;
        await Navigate(Path);
    });

    private bool CanCreateFolder() => NewFolderName.Trim().Length > 0 && NewFolderName.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0;

    [RelayCommand]
    private Task Upload() => run(async () =>
    {
        var local = await FilePickers.OpenAsync(Strings.Files_PickUpload);
        if (local is null) return;
        await using var stream = File.OpenRead(local);
        await using var tar = TarFiles.CreateFromStream(System.IO.Path.GetFileName(local), stream);
        await docker.UploadAsync(container().Id, Path, tar);
        await Navigate(Path);
    });

    [RelayCommand]
    private Task Download() => run(async () =>
    {
        if (SelectedEntry is not { IsDirectory: false } entry) return;
        var local = await FilePickers.SaveAsync(Strings.Files_PickDownload, entry.Name);
        if (local is null) return;
        try
        {
            await using var stream = File.Create(local);
            await docker.DownloadFileAsync(container().Id, ContainerPath.Combine(Path, entry.Name), stream);
        }
        catch
        {
            // Don't leave an empty or half-written file that looks like a successful copy.
            try { File.Delete(local); } catch { /* best effort */ }
            throw;
        }
    });
}
