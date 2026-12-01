using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>
/// Recognises "Windows refused access" when opening the Docker engine's connection and explains it. The engine only lets
/// administrators and the members of its configured group in, so the usual fix is to run DockWhale as administrator.
/// </summary>
public static class AccessDeniedErrors
{
    /// <summary>True when the exception, or anything inside it, is Windows saying access is denied.</summary>
    public static bool IsAccessDenied(Exception? ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is UnauthorizedAccessException) return true;
            if (e.Message.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)) return true;
            if (e.Message.Contains("Access to the path", StringComparison.OrdinalIgnoreCase)
                && e.Message.Contains("denied", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>The explanation for a denied connection, or null when the exception is some other failure.</summary>
    public static string? Describe(Exception? ex, bool runningAsAdministrator)
    {
        if (!IsAccessDenied(ex)) return null;
        return runningAsAdministrator ? Strings.Error_AccessDeniedAdmin : Strings.Error_AccessDeniedNotAdmin;
    }

    /// <summary>True when a restart as administrator is the fix: the connection was denied and DockWhale is not elevated.</summary>
    public static bool OffersRestart(Exception? ex, bool runningAsAdministrator) => IsAccessDenied(ex) && !runningAsAdministrator;
}
