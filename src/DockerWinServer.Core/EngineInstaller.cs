using System.IO.Compression;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

public sealed record SetupProgress(string Message, double? Percent = null);

public sealed record InstallResult(bool Success, bool RebootRequired, string Message);

/// <summary>
/// Installs the free Docker Engine (Moby build from download.docker.com) as a Windows service.
/// Idempotent where possible, so it can be resumed after the reboot the Containers feature may require.
/// Never run this when a 'docker' service already exists.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class EngineInstaller
{
    public const string IndexUrl = "https://download.docker.com/win/static/stable/x86_64/";
    public const string UsersGroup = "docker-users";

    private static readonly HttpClient Http = CreateHttp();

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Docker");

    public static string ConfigDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "docker", "config");

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DockerWinServer");
        return http;
    }

    [GeneratedRegex(@"docker-(\d+)\.(\d+)\.(\d+)\.zip", RegexOptions.CultureInvariant)]
    private static partial Regex ZipNamePattern();

    /// <summary>Picks the highest docker-X.Y.Z.zip from the static-binaries directory listing.</summary>
    public static string? PickLatestZip(string indexHtml)
    {
        string? best = null;
        Version? bestVersion = null;
        foreach (Match m in ZipNamePattern().Matches(indexHtml))
        {
            var v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            if (bestVersion is null || v > bestVersion)
            {
                bestVersion = v;
                best = m.Value;
            }
        }
        return best;
    }

    /// <summary>Whether the static-binaries listing offers a checksum file for <paramref name="zipName"/>.</summary>
    public static bool HasChecksum(string indexHtml, string zipName) =>
        indexHtml.Contains($"\"{zipName}.sha256\"", StringComparison.Ordinal);

    public async Task<InstallResult> InstallAsync(IProgress<SetupProgress> progress, CancellationToken ct = default)
    {
        string? tempZip = null, tempDir = null;
        try
        {
            if (!Elevation.IsAdministrator())
                return new(false, false, Strings.EngineInstall_NeedAdmin);

            // 1. Windows Containers feature
            progress.Report(new(Strings.EngineInstall_EnablingContainers));
            if (await EnableContainersFeatureAsync(ct))
                return new(true, true, Strings.EngineInstall_RestartRequired);

            // 2. Download
            progress.Report(new(Strings.EngineInstall_LookingUp));
            var index = await Http.GetStringAsync(IndexUrl, ct);
            var zipName = PickLatestZip(index)
                          ?? throw new InvalidOperationException(Strings.EngineInstall_NoDownload.Fmt(IndexUrl));

            tempZip = Path.Combine(Path.GetTempPath(), $"dws-{Guid.NewGuid():N}.zip");
            await DownloadAsync(IndexUrl + zipName, tempZip, zipName, progress, ct);

            // Docker publishes a .sha256 next to recent zips. When the listing has one, the download must match it.
            if (HasChecksum(index, zipName))
            {
                progress.Report(new(Strings.EngineInstall_CheckingDownload));
                var expected = ComposeInstaller.ParseChecksum(await Http.GetStringAsync(IndexUrl + zipName + ".sha256", ct))
                               ?? throw new InvalidOperationException(Strings.EngineInstall_ChecksumUnreadable);
                string actual;
                await using (var stream = File.OpenRead(tempZip))
                    actual = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(stream, ct));
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.EngineInstall_ChecksumMismatch);
            }

            // 3. Extract + copy
            progress.Report(new(Strings.EngineInstall_CopyingFiles.Fmt(InstallDir)));
            tempDir = Path.Combine(Path.GetTempPath(), $"dws-{Guid.NewGuid():N}");
            var extractTo = tempDir;
            var zip = tempZip;
            // File work runs off the caller's (UI) thread so the window keeps responding.
            await Task.Run(() =>
            {
                ZipFile.ExtractToDirectory(zip, extractTo);
                var source = Path.Combine(extractTo, "docker");
                if (!Directory.Exists(source)) source = extractTo;
                Directory.CreateDirectory(InstallDir);
                foreach (var file in Directory.GetFiles(source))
                    File.Copy(file, Path.Combine(InstallDir, Path.GetFileName(file)), overwrite: true);
            }, ct);
            AddToMachinePath(InstallDir);

            // 4. Access control + daemon config
            progress.Report(new(Strings.EngineInstall_ConfiguringAccess.Fmt(UsersGroup)));
            await ConfigureAccessAsync(progress, ct);

            // 5. Register + start the service
            progress.Report(new(Strings.EngineInstall_Registering));
            var dockerd = Path.Combine(InstallDir, "dockerd.exe");
            var (code, _, err) = await ProcessRunner.RunAsync(dockerd, ["--register-service"], ct, TimeSpan.FromMinutes(1));
            if (code != 0) throw new InvalidOperationException(Strings.EngineInstall_RegisterFailed.Fmt(err.Trim()));

            progress.Report(new(Strings.EngineInstall_Starting));
            // WaitForStatus blocks for up to 90 s; keep it off the caller's (UI) thread.
            await Task.Run(() =>
            {
                using var sc = new ServiceController(EngineDetector.ServiceName);
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(90));
            }, ct);

            // 6. Verify
            progress.Report(new(Strings.EngineInstall_Verifying));
            await VerifyAsync(ct);

            return new(true, false, Strings.EngineInstall_Done.Fmt(UsersGroup));
        }
        catch (OperationCanceledException)
        {
            return new(false, false, Strings.Installer_Cancelled);
        }
        catch (Exception ex)
        {
            return new(false, false, ex.Message);
        }
        finally
        {
            TryDelete(tempZip);
            if (tempDir is not null) try { Directory.Delete(tempDir, true); } catch { /* best effort */ }
        }
    }

    /// <summary>Returns true when a restart is required before continuing.</summary>
    private static async Task<bool> EnableContainersFeatureAsync(CancellationToken ct)
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            if (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue) {
                $r = Install-WindowsFeature -Name Containers
                if ("$($r.RestartNeeded)" -eq 'Yes') { 'RESTART' } else { 'OK' }
            } else {
                $r = Enable-WindowsOptionalFeature -Online -FeatureName Containers -All -NoRestart
                if ($r.RestartNeeded) { 'RESTART' } else { 'OK' }
            }
            """;
        var (code, output, error) = await ProcessRunner.PowerShellAsync(script, ct);
        if (code != 0)
            throw new InvalidOperationException(Strings.EngineInstall_FeatureFailed.Fmt(error.Length > 0 ? error.Trim() : output.Trim()));
        return output.Contains("RESTART", StringComparison.Ordinal);
    }

    private static async Task DownloadAsync(string url, string destination, string label, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = File.Create(destination);
        var buffer = new byte[81920];
        long done = 0;
        var lastReport = DateTime.MinValue;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (DateTime.UtcNow - lastReport > TimeSpan.FromMilliseconds(150))
            {
                lastReport = DateTime.UtcNow;
                var pct = total is > 0 ? done * 100.0 / total : null;
                var text = total is > 0
                    ? Strings.Installer_DownloadOf.Fmt(label, ImageItem.FormatSize(done), ImageItem.FormatSize(total.Value))
                    : Strings.Installer_Download.Fmt(label, ImageItem.FormatSize(done));
                progress.Report(new(text, pct));
            }
        }
    }

    private static void AddToMachinePath(string dir)
    {
        var current = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? "";
        var present = current.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Any(p => p.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        if (!present)
            Environment.SetEnvironmentVariable("Path", current.TrimEnd(';') + ";" + dir, EnvironmentVariableTarget.Machine);
    }

    private static async Task ConfigureAccessAsync(IProgress<SetupProgress> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(ConfigDir);
        var daemonJson = Path.Combine(ConfigDir, "daemon.json");
        if (!File.Exists(daemonJson))
            File.WriteAllText(daemonJson, $$"""{ "group": "{{UsersGroup}}" }""");

        // Group creation is best effort (not available on domain controllers); administrators always have access.
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().Name.Replace("'", "''");
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            if (-not (Get-LocalGroup -Name '{{UsersGroup}}' -ErrorAction SilentlyContinue)) {
                New-LocalGroup -Name '{{UsersGroup}}' -Description 'Users allowed to use the Docker engine' | Out-Null
            }
            Add-LocalGroupMember -Group '{{UsersGroup}}' -Member '{{user}}' -ErrorAction SilentlyContinue
            """;
        var (code, output, error) = await ProcessRunner.PowerShellAsync(script, ct);
        if (code != 0)
            progress.Report(new(Strings.EngineInstall_GroupWarning.Fmt(UsersGroup, error.Length > 0 ? error.Trim() : output.Trim())));
    }

    private static async Task VerifyAsync(CancellationToken ct)
    {
        using var docker = new DockerService();
        Exception? last = null;
        for (var i = 0; i < 30; i++)
        {
            try
            {
                await docker.ConnectAsync(DockerService.DefaultPipe, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                await Task.Delay(1000, ct);
            }
        }
        throw new InvalidOperationException(Strings.EngineInstall_NotResponding.Fmt(last?.Message));
    }

    private static void TryDelete(string? path)
    {
        if (path is null) return;
        try { File.Delete(path); } catch { /* best effort */ }
    }
}
