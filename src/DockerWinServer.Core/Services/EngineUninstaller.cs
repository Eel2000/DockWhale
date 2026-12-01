using System.Runtime.Versioning;
using System.ServiceProcess;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Services;

/// <summary>
/// Removes the Docker engine that <see cref="EngineInstaller"/> installed: stops and unregisters the service, deletes the
/// engine files, takes the folder out of PATH and, if asked, deletes the engine's data. It refuses to touch an engine that
/// DockWhale did not install (Docker Desktop, another vendor's build, a different folder).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class EngineUninstaller
{
    /// <summary>True when the Docker service on this machine is the one DockWhale installed.</summary>
    public static async Task<bool> CanRemoveAsync(CancellationToken ct = default)
    {
        var detection = await EngineDetector.DetectAsync(ct);
        return detection.ServiceInstalled
               && !detection.DockerDesktopDetected
               && EngineRemovalPlan.IsOurs(detection.ServiceBinaryPath, EngineInstaller.InstallDir);
    }

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "docker");

    public async Task<RemovalResult> RemoveAsync(bool deleteData, IProgress<SetupProgress> progress, CancellationToken ct = default)
    {
        try
        {
            if (!Elevation.IsAdministrator())
                return new(false, Strings.Remove_NeedAdmin);

            if (!await CanRemoveAsync(ct))
                return new(false, Strings.Remove_NotOurs);

            var installDir = EngineInstaller.InstallDir;
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!EngineRemovalPlan.SafeToDelete(installDir, programFiles, Directory.Exists))
                return new(false, Strings.Remove_NotOurs);

            // 1. Stop the service
            progress.Report(new(Strings.Remove_Stopping));
            await Task.Run(StopService, ct);

            // 2. Unregister it
            progress.Report(new(Strings.Remove_Unregistering));
            var dockerd = Path.Combine(installDir, "dockerd.exe");
            if (File.Exists(dockerd))
            {
                var (code, _, err) = await ProcessRunner.RunAsync(dockerd, ["--unregister-service"], ct, TimeSpan.FromMinutes(1));
                if (code != 0) throw new InvalidOperationException(Strings.Remove_UnregisterFailed.Fmt(err.Trim()));
            }

            // 3. The engine's data, only when asked
            if (deleteData)
            {
                progress.Report(new(Strings.Remove_DeletingData.Fmt(DataDir)));
                await DeleteDataAsync(ct);
            }
            else
            {
                DeleteDefaultDaemonJson();
            }

            // 4. The engine files, then PATH
            progress.Report(new(Strings.Remove_DeletingFiles.Fmt(installDir)));
            await Task.Run(() => DeleteFolder(installDir), ct);
            RemoveFromMachinePath(installDir);

            return new(true, deleteData ? Strings.Remove_DoneAll : Strings.Remove_DoneKeptData.Fmt(DataDir));
        }
        catch (OperationCanceledException)
        {
            return new(false, Strings.Installer_Cancelled);
        }
        catch (Exception ex)
        {
            return new(false, Strings.Remove_Failed.Fmt(UserText.Sanitize(ex.Message)));
        }
    }

    private static void StopService()
    {
        using var sc = new ServiceController(EngineDetector.ServiceName);
        try
        {
            if (sc.Status is ServiceControllerStatus.Stopped) return;
            sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(90));
        }
        catch (InvalidOperationException)
        {
            // The service is already gone or cannot be queried: nothing to stop.
        }
    }

    /// <summary>Windows image layers carry their own permissions, so ownership is taken before the folder is deleted.</summary>
    private static async Task DeleteDataAsync(CancellationToken ct)
    {
        if (!Directory.Exists(DataDir)) return;
        var path = DataDir.Replace("'", "''");
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $p = '{{path}}'
            if (Test-Path -LiteralPath $p) {
                takeown /F $p /R /D Y | Out-Null
                icacls $p /grant Administrators:F /T /C /Q | Out-Null
                Remove-Item -LiteralPath $p -Recurse -Force
            }
            """;
        var (code, output, error) = await ProcessRunner.PowerShellAsync(script, ct);
        if (code != 0)
            throw new InvalidOperationException(Strings.Remove_DataFailed.Fmt(error.Length > 0 ? error.Trim() : output.Trim()));
    }

    private static void DeleteDefaultDaemonJson()
    {
        var file = Path.Combine(EngineInstaller.ConfigDir, "daemon.json");
        try
        {
            if (File.Exists(file) && EngineRemovalPlan.IsDefaultDaemonJson(File.ReadAllText(file))) File.Delete(file);
        }
        catch (IOException) { /* a leftover config file is harmless */ }
    }

    /// <summary>The service may take a moment to let go of its files, so the delete is retried a few times.</summary>
    private static void DeleteFolder(string dir)
    {
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 6) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (attempt < 6) { Thread.Sleep(500); }
        }
    }

    private static void RemoveFromMachinePath(string dir)
    {
        var current = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? "";
        var updated = EngineRemovalPlan.RemoveFromPath(current, dir);
        if (!updated.Equals(current, StringComparison.Ordinal))
            Environment.SetEnvironmentVariable("Path", updated, EnvironmentVariableTarget.Machine);
    }
}
