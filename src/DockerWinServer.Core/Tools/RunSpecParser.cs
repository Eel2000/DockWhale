using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

/// <summary>Reads the free-text boxes of the run form (one entry per line) and reports problems in plain words.</summary>
public static partial class RunSpecParser
{
    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_.\-]*$")]
    private static partial Regex ContainerName();

    [GeneratedRegex(@"^(?:(?<host>\d{1,5}):)?(?<container>\d{1,5})(?:/(?<proto>tcp|udp))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Port();

    // source: a drive path, a UNC path or a volume name; target: a drive path inside the container.
    [GeneratedRegex(@"^(?<src>[A-Za-z]:\\[^:]*|\\\\[^:]+|[A-Za-z0-9][A-Za-z0-9_.\-]*):(?<dst>[A-Za-z]:\\[^:]*)(?::(?<mode>ro|rw))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Volume();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.\-]*=")]
    private static partial Regex EnvLine();

    public static IEnumerable<string> Lines(string? text) =>
        (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0);

    public static PortMapping? ParsePort(string line)
    {
        if (Port().Match(line) is not { Success: true } m) return null;
        var host = m.Groups["host"].Value;
        var container = m.Groups["container"].Value;
        if (!ValidPort(container) || (host.Length > 0 && !ValidPort(host))) return null;
        return new PortMapping(host, container, m.Groups["proto"].Success ? m.Groups["proto"].Value.ToLowerInvariant() : "tcp");
    }

    private static bool ValidPort(string s) => int.TryParse(s, out var n) && n is >= 1 and <= 65535;

    public static VolumeMapping? ParseVolume(string line)
    {
        if (Volume().Match(line) is not { Success: true } m) return null;
        return new VolumeMapping(m.Groups["src"].Value, m.Groups["dst"].Value, m.Groups["mode"].Value.Equals("ro", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Builds a <see cref="RunSpec"/> from the form. Errors are user-facing sentences; the spec is null when there are any.
    /// </summary>
    public static (RunSpec? Spec, IReadOnlyList<string> Errors) Parse(
        string image, string name, string ports, string volumes, string env,
        RestartMode restart, IsolationMode isolation, string network)
    {
        var errors = new List<string>();

        var reference = ImageReference.Parse(image);
        if (reference is null) errors.Add(Strings.Run_Err_Image);

        var cleanName = name.Trim();
        if (cleanName.Length > 0 && !ContainerName().IsMatch(cleanName)) errors.Add(Strings.Run_Err_Name);

        var portList = new List<PortMapping>();
        foreach (var line in Lines(ports))
        {
            if (ParsePort(line) is { } p) portList.Add(p);
            else errors.Add(Strings.Run_Err_Port.Fmt(line));
        }
        if (portList.GroupBy(p => (p.HostPort, p.Protocol)).Any(g => g.Key.HostPort.Length > 0 && g.Count() > 1))
            errors.Add(Strings.Run_Err_PortTwice);

        var volumeList = new List<VolumeMapping>();
        foreach (var line in Lines(volumes))
        {
            if (ParseVolume(line) is { } v) volumeList.Add(v);
            else errors.Add(Strings.Run_Err_Volume.Fmt(line));
        }

        var envList = new List<string>();
        foreach (var line in Lines(env))
        {
            if (EnvLine().IsMatch(line)) envList.Add(line);
            else errors.Add(Strings.Run_Err_Env.Fmt(line));
        }

        if (errors.Count > 0 || reference is null) return (null, errors);
        return (new RunSpec(reference.Display, cleanName, portList, volumeList, envList, restart, isolation, network.Trim()), errors);
    }
}
