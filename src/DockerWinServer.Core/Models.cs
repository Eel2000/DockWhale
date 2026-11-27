using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core;

public sealed record ContainerItem(
    string Id,
    string Name,
    string Image,
    string State,
    string Status,
    string Ports,
    DateTime Created)
{
    public string ShortId => Id.Length > 12 ? Id[..12] : Id;
    public bool IsRunning => string.Equals(State, "running", StringComparison.OrdinalIgnoreCase);
}

public sealed record ImageItem(
    string Id,
    string Repository,
    string Tag,
    long SizeBytes,
    DateTime Created)
{
    public string ShortId => Id.StartsWith("sha256:") && Id.Length > 19 ? Id[7..19] : Id;
    public string SizeText => FormatSize(SizeBytes);

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.##} {units[unit]}";
    }
}

public sealed record EngineInfo(
    string Version,
    string ApiVersion,
    string OperatingSystem,
    string KernelVersion,
    string Isolation,
    int ContainersRunning,
    int ContainersTotal,
    int Images)
{
    public string ContainersSummary => Strings.Engine_ContainersSummary.Fmt(ContainersRunning, ContainersTotal);
}

public enum CheckStatus { Ok, Warning, Error }

public sealed record ReadinessCheck(string Name, CheckStatus Status, string Detail, string? Fix = null)
{
    public string Icon => Status switch
    {
        CheckStatus.Ok => "✔",
        CheckStatus.Warning => "!",
        _ => "✖",
    };

    public bool IsOk => Status == CheckStatus.Ok;
    public bool IsWarning => Status == CheckStatus.Warning;
    public bool IsError => Status == CheckStatus.Error;
    public bool HasFix => Status != CheckStatus.Ok && !string.IsNullOrEmpty(Fix);
}
