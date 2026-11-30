using System.Text.RegularExpressions;

namespace DockerWinServer.Core;

/// <summary>How an image's Windows build relates to the host that would run it.</summary>
public enum ImageRuns
{
    /// <summary>Not a Windows image (or build unknown): the build rule does not apply.</summary>
    NotApplicable,
    /// <summary>Same build as the host: runs with process isolation.</summary>
    SameBuild,
    /// <summary>Older than the host: only runs under Hyper-V isolation.</summary>
    NeedsHyperV,
    /// <summary>Newer than the host: cannot run here at all.</summary>
    Unsupported,
}

/// <summary>How a container's image compares with its host, as shown in the "Image vs host" column.</summary>
public enum Compat { Unknown, Matches, HyperV, Mismatch }

public enum ContainerStateKind { Running, Restarting, Stopped, Failed }

/// <summary>
/// Windows container rules: process isolation needs the image build to equal the host build, while Hyper-V
/// isolation lets an older image run on a newer host. Pure functions so they can be tested without an engine.
/// </summary>
public static partial class WindowsBuild
{
    [GeneratedRegex(@"^\s*\d+\.\d+\.(\d+)")]
    private static partial Regex OsVersionPattern();      // image os.version, e.g. 10.0.20348.2762

    [GeneratedRegex(@"(\d+)\.(\d+)\s+(\d+)")]
    private static partial Regex KernelPattern();          // docker info KernelVersion, e.g. "10.0 20348 (20348.2762.amd64fre...)"

    [GeneratedRegex(@"\((\d+\.\d+)")]
    private static partial Regex KernelFullPattern();

    [GeneratedRegex(@"OS Build (\d+\.\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex OsBuildPattern();          // docker info OperatingSystem, e.g. "... (OS Build 20348.2762)"

    [GeneratedRegex(@"Exited \((-?\d+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex ExitCodePattern();

    /// <summary>The build number from an image os.version such as "10.0.20348.2762" (20348).</summary>
    public static int? ParseBuild(string? osVersion)
        => osVersion is not null && OsVersionPattern().Match(osVersion) is { Success: true } m
            ? int.Parse(m.Groups[1].Value)
            : null;

    /// <summary>The host build from the engine's kernel version string.</summary>
    public static int? ParseKernelBuild(string? kernelVersion)
        => kernelVersion is not null && KernelPattern().Match(kernelVersion) is { Success: true } m
            ? int.Parse(m.Groups[3].Value)
            : null;

    /// <summary>"20348.2762" when the kernel string carries the revision, otherwise just the build number.</summary>
    public static string? ParseKernelFull(string? kernelVersion)
        => kernelVersion is not null && KernelFullPattern().Match(kernelVersion) is { Success: true } m
            ? m.Groups[1].Value
            : ParseKernelBuild(kernelVersion)?.ToString();

    /// <summary>"20348.2762" from the engine's OS string, which (unlike the kernel string) carries the revision.</summary>
    public static string? ParseOsBuildFull(string? operatingSystem)
        => operatingSystem is not null && OsBuildPattern().Match(operatingSystem) is { Success: true } m
            ? m.Groups[1].Value
            : null;

    public static ImageRuns Runs(string? imageOs, string? imageOsVersion, int? hostBuild)
    {
        if (!string.Equals(imageOs, "windows", StringComparison.OrdinalIgnoreCase)) return ImageRuns.NotApplicable;
        if (ParseBuild(imageOsVersion) is not { } image || hostBuild is not { } host) return ImageRuns.NotApplicable;
        return image == host ? ImageRuns.SameBuild : image < host ? ImageRuns.NeedsHyperV : ImageRuns.Unsupported;
    }

    /// <summary>"process" or "hyperv". A blank or "default" container setting means the engine default.</summary>
    public static string NormalizeIsolation(string? containerIsolation, string? engineDefault)
    {
        var value = string.IsNullOrWhiteSpace(containerIsolation) || containerIsolation.Equals("default", StringComparison.OrdinalIgnoreCase)
            ? engineDefault
            : containerIsolation;
        return string.IsNullOrWhiteSpace(value) ? "" : value.ToLowerInvariant();
    }

    public static Compat CompatFor(ImageRuns runs, string normalizedIsolation) => runs switch
    {
        ImageRuns.NotApplicable => Compat.Unknown,
        ImageRuns.Unsupported => Compat.Mismatch,
        _ when normalizedIsolation == "hyperv" => Compat.HyperV,
        ImageRuns.SameBuild => Compat.Matches,
        _ => Compat.Mismatch, // older image under process isolation will not start
    };

    public static ContainerStateKind Classify(string? state, string? status, Compat compat)
    {
        if (string.Equals(state, "running", StringComparison.OrdinalIgnoreCase)) return ContainerStateKind.Running;
        if (string.Equals(state, "restarting", StringComparison.OrdinalIgnoreCase)) return ContainerStateKind.Restarting;
        if (compat == Compat.Mismatch) return ContainerStateKind.Failed;
        if (status is not null && ExitCodePattern().Match(status) is { Success: true } m && m.Groups[1].Value != "0")
            return ContainerStateKind.Failed;
        return ContainerStateKind.Stopped;
    }

    /// <summary>"41 s", "12 min", "3 h", "3 d". Empty when the container is not running.</summary>
    public static string FormatUptime(DateTime? startedUtc, DateTime nowUtc)
    {
        if (startedUtc is not { } start) return "";
        var span = nowUtc - start;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return span.TotalSeconds < 60 ? $"{(int)span.TotalSeconds} s"
            : span.TotalMinutes < 60 ? $"{(int)span.TotalMinutes} min"
            : span.TotalHours < 24 ? $"{(int)span.TotalHours} h"
            : $"{(int)span.TotalDays} d";
    }
}
