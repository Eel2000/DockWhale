using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace DockerWinServer.App.Tools;

/// <summary>Closes the app from code (used after it has started a copy of itself with administrator rights).</summary>
public static class AppShutdown
{
    public static void Now() =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
}
