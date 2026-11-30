using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

/// <summary>A published Docker Compose release, resolved for this computer's processor architecture.</summary>
/// <param name="Tag">Release tag, e.g. v2.40.3 (informational: nothing is pinned to it).</param>
/// <param name="AssetName">File name of the Windows plugin for this architecture.</param>
/// <param name="DownloadUrl">Where to download it (always under the repository's releases).</param>
/// <param name="ChecksumUrl">The release's own .sha256 asset, when it publishes one.</param>
/// <param name="Digest">The SHA-256 GitHub records for the asset, when present (fallback to the .sha256 asset).</param>
public sealed record ComposeRelease(string Tag, string AssetName, string DownloadUrl, string? ChecksumUrl, string? Digest);

/// <summary>
/// Installs the Docker Compose v2 CLI plugin from the official GitHub releases. The latest release is looked up at
/// install time (no version or download URL is hard-coded); its published SHA-256 is verified before the binary is
/// placed where the Docker CLI looks for plugins.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class ComposeInstaller
{
    /// <summary>The only fixed coordinate: which project to ask. Everything else is read from its latest release.</summary>
    public const string Repository = "docker/compose";

    private static string ReleasesApi => $"https://api.github.com/repos/{Repository}/releases/latest";

    /// <summary>Downloads are only accepted from this repository's releases, whatever the API response says.</summary>
    private static string DownloadPrefix => $"https://github.com/{Repository}/releases/download/";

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

    /// <summary>How Compose names its Windows builds for a processor architecture; null when none exists.</summary>
    public static string? AssetArchitecture(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "x86_64",
        Architecture.Arm64 => "aarch64",
        _ => null,
    };

    /// <summary>
    /// Chooses the Windows plugin for <paramref name="architecture"/> from a GitHub "latest release" response, together
    /// with its checksum source. Returns null when the release has no build for this architecture.
    /// </summary>
    public static ComposeRelease? PickRelease(string releaseJson, Architecture architecture)
    {
        if (AssetArchitecture(architecture) is not { } arch) return null;
        var wanted = $"docker-compose-windows-{arch}.exe";

        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        string? binaryUrl = null, checksumUrl = null, digest = null;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            if (name is null || url is null || !url.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase)) continue;

            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                binaryUrl = url;
                if (asset.TryGetProperty("digest", out var d) && d.GetString() is { } text
                    && text.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    digest = ParseChecksum(text[7..]);
            }
            else if (name.Equals(wanted + ".sha256", StringComparison.OrdinalIgnoreCase))
            {
                checksumUrl = url;
            }
        }

        if (binaryUrl is null) return null;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        return new ComposeRelease(tag, wanted, binaryUrl, checksumUrl, digest);
    }

    /// <summary>Asks GitHub for the newest published Compose release that has a build for this computer.</summary>
    public static async Task<ComposeRelease> ResolveLatestAsync(CancellationToken ct = default)
    {
        string json;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await Http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException(Strings.ComposeInstall_LookupFailed.Fmt(ex.Message), ex);
        }

        return PickRelease(json, RuntimeInformation.OSArchitecture)
               ?? throw new InvalidOperationException(Strings.ComposeInstall_NoRelease.Fmt(RuntimeInformation.OSArchitecture));
    }

    public async Task<InstallResult> InstallAsync(IProgress<SetupProgress> progress, CancellationToken ct = default)
    {
        string? temp = null;
        try
        {
            if (!Elevation.IsAdministrator())
                return new(false, false, Strings.ComposeInstall_NeedAdmin);

            progress.Report(new(Strings.ComposeInstall_LookingUp));
            var release = await ResolveLatestAsync(ct);

            // Prefer the release's own checksum file; fall back to the digest GitHub records for the asset.
            progress.Report(new(Strings.ComposeInstall_FetchChecksum));
            var expected = release.ChecksumUrl is { } checksumUrl
                ? ParseChecksum(await Http.GetStringAsync(checksumUrl, ct))
                : release.Digest;
            expected ??= release.Digest;
            if (expected is null)
                throw new InvalidOperationException(Strings.ComposeInstall_ChecksumUnreadable);

            temp = Path.Combine(Path.GetTempPath(), $"dws-compose-{Guid.NewGuid():N}.exe");
            await DownloadAsync(release.DownloadUrl, temp, progress, ct);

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

    private static async Task DownloadAsync(string url, string destination, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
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
