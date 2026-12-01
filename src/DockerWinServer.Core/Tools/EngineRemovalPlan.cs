namespace DockerWinServer.Core.Tools;

/// <summary>
/// The safety rules for removing the Docker engine. Everything here is a pure decision, so it can be tested without
/// touching a real machine. The rule behind all of it: only remove what DockWhale itself installed.
/// </summary>
public static class EngineRemovalPlan
{
    /// <summary>True when the Docker service runs the dockerd.exe that sits in the install folder DockWhale uses.</summary>
    public static bool IsOurs(string? serviceBinaryPath, string installDir)
    {
        if (string.IsNullOrWhiteSpace(serviceBinaryPath)) return false;
        var expected = Path.Combine(installDir, "dockerd.exe");
        return SamePath(serviceBinaryPath, expected);
    }

    /// <summary>
    /// The install folder may be deleted only if it is a folder named "Docker" directly under Program Files and does not
    /// contain Docker Desktop (which installs into "Program Files\Docker\Docker"). Anything else is left alone.
    /// </summary>
    public static bool SafeToDelete(string installDir, string programFiles, Func<string, bool> directoryExists)
    {
        if (string.IsNullOrWhiteSpace(installDir) || string.IsNullOrWhiteSpace(programFiles)) return false;

        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir));
        var parent = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(dir) ?? "");
        if (!parent.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(programFiles)), StringComparison.OrdinalIgnoreCase)) return false;
        if (!Path.GetFileName(dir).Equals("Docker", StringComparison.OrdinalIgnoreCase)) return false;

        return !directoryExists(Path.Combine(dir, "Docker"));   // Docker Desktop lives here
    }

    /// <summary>The machine PATH without the install folder (what DockWhale added), keeping every other entry as it was.</summary>
    public static string RemoveFromPath(string pathValue, string dir)
    {
        var wanted = dir.TrimEnd('\\', '/');
        var kept = pathValue.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.TrimEnd('\\', '/').Equals(wanted, StringComparison.OrdinalIgnoreCase));
        return string.Join(';', kept);
    }

    /// <summary>True when daemon.json is still exactly the file DockWhale wrote (only the access group), so it is safe to delete.</summary>
    public static bool IsDefaultDaemonJson(string content)
    {
        var compact = new string(content.Where(c => !char.IsWhiteSpace(c)).ToArray());
        return compact.Equals($"{{\"group\":\"{EngineInstaller.UsersGroup}\"}}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool SamePath(string a, string b)
    {
        static string Clean(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Trim().Trim('"')));
        try { return Clean(a).Equals(Clean(b), StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }
}
