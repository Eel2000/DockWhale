using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace DockerWinServer.Core.Tools;

[SupportedOSPlatform("windows")]
public static class Elevation
{
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Starts this app again through the Windows prompt. Returns false if the user declined it.</summary>
    public static bool RestartElevated(params string[] args)
    {
        var processPath = Environment.ProcessPath!;
        var psi = new ProcessStartInfo(processPath)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.CurrentDirectory,
            Arguments = ElevationPolicy.RelaunchArguments(processPath, Assembly.GetEntryAssembly()?.Location, args),
        };
        try
        {
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception)
        {
            return false; // UAC prompt cancelled
        }
    }
}
