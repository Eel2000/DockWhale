using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.ViewModels;

/// <summary>Settings → Registries: sign in to Docker Hub or a private registry so pull and push work for private images.</summary>
public sealed partial class RegistriesViewModel(DockerService docker, RegistryStore store) : ViewModelBase
{
    public ObservableCollection<RegistryRow> Logins { get; } = [];

    [ObservableProperty] public partial bool HasNoLogins { get; set; } = true;

    [ObservableProperty] public partial string Server { get; set; } = "";
    [ObservableProperty] public partial string Username { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial string Secret { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsBusy { get; set; }

    public bool CanEdit => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage), nameof(MessageIsBad), nameof(MessageIsGood))]
    public partial string Message { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MessageIsBad), nameof(MessageIsGood))]
    public partial bool IsError { get; set; }

    public bool HasMessage => Message.Length > 0;
    public bool MessageIsBad => HasMessage && IsError;
    public bool MessageIsGood => HasMessage && !IsError;

    /// <summary>Reads the saved sign-ins (the passwords stay in the store; only names are shown).</summary>
    public void Reload()
    {
        Logins.Clear();
        foreach (var l in store.Load().OrderBy(l => l.Server, StringComparer.OrdinalIgnoreCase))
            Logins.Add(new RegistryRow(l.Server, l.Username));
        HasNoLogins = Logins.Count == 0;
    }

    private bool CanSignIn() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        if (Username.Trim().Length == 0 || Secret.Length == 0)
        {
            IsError = true;
            Message = Strings.Registry_Missing;
            return;
        }

        var login = new RegistryLogin(RegistryNames.Normalize(Server), Username.Trim(), Secret);
        IsBusy = true;
        IsError = false;
        Message = Strings.Registry_Checking;
        try
        {
            // The engine asks the registry itself, so a wrong password is caught here and never saved.
            await docker.CheckLoginAsync(login);
            store.Upsert(login);
            Reload();
            IsError = false;
            Message = Strings.Registry_SignedIn.Fmt(RegistryNames.Display(login.Server));
            Server = Username = Secret = "";
        }
        catch (Exception ex)
        {
            IsError = true;
            Message = Strings.Registry_Failed.Fmt(UserText.Sanitize(ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SignOut(RegistryRow? row)
    {
        if (row is null) return;
        store.Remove(row.Server);
        Reload();
        Message = "";
    }
}
