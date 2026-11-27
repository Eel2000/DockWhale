using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

/// <summary>
/// Installs the Docker Compose v2 CLI plugin from the official GitHub release, verifying its
/// published SHA-256 before it is placed where the Docker CLI looks for plugins.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class ComposeInstaller
{
    public const string DownloadUrl =
        "https://github.com/docker/compose/releases/latest/download/docker-compose-windows-x86_64.exe";

    private static readonly HttpClient Http = CreateHttp();

    /// <summary>Directory the Docker CLI scans for plugins on Windows (all users).</summary>
    public static string PluginDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Docker", "cli-plugins");

    public static string PluginPath => Path.Combine(PluginDir, "docker-compose.exe");

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DockerWinServer");
        return http;
    }

    [GeneratedRegex(@"\b([0-9a-fA-F]{64})\b")]
    private static partial Regex Sha256Pattern();

    /// <summary>Extracts the hex digest from a '.sha256' file ("hash *filename" or just "hash").</summary>
    public static string? ParseChecksum(string content)
    {
        var m = Sha256Pattern().Match(content);
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    public async Task<InstallResult> InstallAsync(IProgress<SetupProgress> progress, CancellationToken ct = default)
    {
        string? temp = null;
        try
        {
            if (!Elevation.IsAdministrator())
                return new(false, false, Strings.ComposeInstall_NeedAdmin);

            progress.Report(new(Strings.ComposeInstall_FetchChecksum));
            var expected = ParseChecksum(await Http.GetStringAsync(DownloadUrl + ".sha256", ct))
                           ?? throw new InvalidOperationException(Strings.ComposeInstall_ChecksumUnreadable);

            temp = Path.Combine(Path.GetTempPath(), $"dws-compose-{Guid.NewGuid():N}.exe");
            await DownloadAsync(temp, progress, ct);

            progress.Report(new(Strings.ComposeInstall_Verifying));
            var actual = await ComputeSha256Async(temp, ct);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.ComposeInstall_Mismatch);

            progress.Report(new(Strings.ComposeInstall_Installing.Fmt(PluginDir)));
            Directory.CreateDirectory(PluginDir);
            File.Copy(temp, PluginPath, overwrite: true);

            progress.Report(new(Strings.ComposeInstall_VerifyingRuns));
            var info = await ComposeDetector.DetectAsync(ct);
            if (!info.Available)
            {
                // No Docker CLI yet: at least confirm the binary itself starts.
                var (code, output, error) = await ProcessRunner.RunAsync(PluginPath, ["version", "--short"], ct, TimeSpan.FromSeconds(15));
                if (code != 0) throw new InvalidOperationException(Strings.ComposeInstall_BinaryFailed.Fmt(error.Trim()));
                return new(true, false, Strings.ComposeInstall_InstalledNoCli.Fmt(output.Trim()));
            }

            return new(true, false, Strings.ComposeInstall_Installed.Fmt(info.Version));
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
            if (temp is not null) try { File.Delete(temp); } catch { /* best effort */ }
        }
    }

    private static async Task DownloadAsync(string destination, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = File.Create(destination);
        var buffer = new byte[81920];
        long done = 0;
        var last = DateTime.MinValue;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (DateTime.UtcNow - last > TimeSpan.FromMilliseconds(150))
            {
                last = DateTime.UtcNow;
                var name = Strings.Installer_ComposeName;
                var text = total is > 0
                    ? Strings.Installer_DownloadOf.Fmt(name, ImageItem.FormatSize(done), ImageItem.FormatSize(total.Value))
                    : Strings.Installer_Download.Fmt(name, ImageItem.FormatSize(done));
                progress.Report(new(text, total is > 0 ? done * 100.0 / total : null));
            }
        }
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
    }
}
