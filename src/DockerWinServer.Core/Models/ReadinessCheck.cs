using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

public sealed record ReadinessCheck(string Name, CheckStatus Status, string Detail, string? Fix = null)
{
    public bool IsOk => Status == CheckStatus.Ok;
    public bool IsWarning => Status == CheckStatus.Warning;
    public bool IsError => Status == CheckStatus.Error;
    public bool HasFix => Status != CheckStatus.Ok && !string.IsNullOrEmpty(Fix);

    /// <summary>Badge text on the Health screen: Ready / Needs attention / Failed.</summary>
    public string BadgeText => Status switch
    {
        CheckStatus.Ok => Strings.Health_Ready,
        CheckStatus.Warning => Strings.Health_Attention,
        _ => Strings.Health_Failed,
    };
}
