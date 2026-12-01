using System.ComponentModel;
using System.Diagnostics;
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

    /// <summary>Relaunches this app through UAC. Returns false if the user declined the prompt.</summary>
    public static bool RestartElevated(params string[] args)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = string.Join(' ', args),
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
