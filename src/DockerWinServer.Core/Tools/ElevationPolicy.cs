namespace DockerWinServer.Core.Tools;

/// <summary>
/// When DockWhale should start a copy of itself with administrator rights. The release exe already asks Windows for them
/// (its manifest); this covers every other way of starting it, such as a debug build or "dotnet run", so the app is
/// elevated by default. Pure decisions, so they can be tested.
/// </summary>
public static class ElevationPolicy
{
    /// <summary>Added to the elevated copy's arguments so a user who cannot elevate is not asked again and again.</summary>
    public const string RelaunchMarker = "--elevated";

    /// <summary>
    /// True when the app is not elevated, no debugger is attached (a debugger cannot follow a relaunch) and this is not
    /// already the elevated copy.
    /// </summary>
    public static bool ShouldRelaunch(bool isAdministrator, bool debuggerAttached, IEnumerable<string> args) =>
        !isAdministrator && !debuggerAttached && !args.Contains(RelaunchMarker, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The command line for the elevated copy: the same arguments plus the marker. When the app was started through the
    /// "dotnet" host (dotnet DockWhale.dll) the assembly has to be named again, or only a bare dotnet would start.
    /// </summary>
    public static string RelaunchArguments(string processPath, string? entryAssemblyPath, IEnumerable<string> args)
    {
        var parts = new List<string>();
        if (IsDotnetHost(processPath) && !string.IsNullOrEmpty(entryAssemblyPath)) parts.Add(Quote(entryAssemblyPath));
        parts.AddRange(args.Where(a => !a.Equals(RelaunchMarker, StringComparison.OrdinalIgnoreCase)).Select(Quote));
        parts.Add(RelaunchMarker);
        return string.Join(' ', parts);
    }

    private static bool IsDotnetHost(string processPath) =>
        Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

    private static string Quote(string argument) =>
        argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0
            ? argument
            : "\"" + argument.Replace("\"", "\\\"") + "\"";
}
