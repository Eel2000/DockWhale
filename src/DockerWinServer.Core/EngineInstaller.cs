using System.IO.Compression;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text.RegularExpressions;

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

    public async Task<InstallResult> InstallAsync(IProgress<SetupProgress> progress, CancellationToken ct = default)
    {
        string? tempZip = null, tempDir = null;
        try
        {
            if (!Elevation.IsAdministrator())
                return new(false, false, "Administrator rights are required to install the Docker Engine.");

            // 1. Windows Containers feature
            progress.Report(new("Enabling the Windows Containers feature…"));
            if (await EnableContainersFeatureAsync(ct))
                return new(true, true,
                    "The Windows Containers feature was enabled, but Windows must restart before the engine can be installed. " +
                    "Restart this server, then open this app again to finish.");

            // 2. Download
            progress.Report(new("Looking up the latest Docker Engine release…"));
            var index = await Http.GetStringAsync(IndexUrl, ct);
            var zipName = PickLatestZip(index)
                          ?? throw new InvalidOperationException("Could not find a Docker Engine download at " + IndexUrl);

            tempZip = Path.Combine(Path.GetTempPath(), $"dws-{Guid.NewGuid():N}.zip");
            await DownloadAsync(IndexUrl + zipName, tempZip, zipName, progress, ct);

            // 3. Extract + copy
            progress.Report(new("Installing files to " + InstallDir + "…"));
            tempDir = Path.Combine(Path.GetTempPath(), $"dws-{Guid.NewGuid():N}");
            ZipFile.ExtractToDirectory(tempZip, tempDir);
            var source = Path.Combine(tempDir, "docker");
            if (!Directory.Exists(source)) source = tempDir;
            Directory.CreateDirectory(InstallDir);
            foreach (var file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(InstallDir, Path.GetFileName(file)), overwrite: true);
            AddToMachinePath(InstallDir);

            // 4. Access control + daemon config
            progress.Report(new($"Creating the '{UsersGroup}' group and daemon configuration…"));
            await ConfigureAccessAsync(progress, ct);

            // 5. Register + start the service
            progress.Report(new("Registering the Docker service…"));
            var dockerd = Path.Combine(InstallDir, "dockerd.exe");
            var (code, _, err) = await ProcessRunner.RunAsync(dockerd, "--register-service", ct, TimeSpan.FromMinutes(1));
            if (code != 0) throw new InvalidOperationException($"dockerd --register-service failed: {err.Trim()}");

            progress.Report(new("Starting the Docker service…"));
            using (var sc = new ServiceController(EngineDetector.ServiceName))
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(90));
            }

            // 6. Verify
            progress.Report(new("Verifying the engine responds…"));
            await VerifyAsync(ct);

            return new(true, false,
                "Docker Engine is installed and running. If your own account was just added to the " +
                $"'{UsersGroup}' group, sign out and back in so non-administrator sessions can use it.");
        }
        catch (OperationCanceledException)
        {
            return new(false, false, "Installation was cancelled.");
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
            throw new InvalidOperationException("Could not enable the Containers feature: " + (error.Length > 0 ? error.Trim() : output.Trim()));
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
                progress.Report(new($"Downloading {label}… {ImageItem.FormatSize(done)}" +
                                    (total is > 0 ? $" of {ImageItem.FormatSize(total.Value)}" : ""), pct));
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
            progress.Report(new($"Warning: could not set up the '{UsersGroup}' group ({(error.Length > 0 ? error.Trim() : output.Trim())}). Only administrators will be able to use Docker."));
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
        throw new InvalidOperationException("The Docker service started but the engine did not respond: " + last?.Message);
    }

    private static void TryDelete(string? path)
    {
        if (path is null) return;
        try { File.Delete(path); } catch { /* best effort */ }
    }
}
