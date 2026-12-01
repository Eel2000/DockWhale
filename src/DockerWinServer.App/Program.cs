using Avalonia;
using System;
using System.Diagnostics;

namespace DockerWinServer.App;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // DockWhale runs elevated by default. The release exe already asks Windows for it (manifest); a debug build or
        // "dotnet run" does not, so it starts an elevated copy of itself and closes. A debugger stays as it is.
        if (OperatingSystem.IsWindows()
            && ElevationPolicy.ShouldRelaunch(Elevation.IsAdministrator(), Debugger.IsAttached, args)
            && Elevation.RestartElevated(args))
            return;

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
