using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

/// <summary>A search result as shown in the Docker Hub list.</summary>
public sealed record HubRepoRow(HubRepository Repository)
{
    public string Name => Repository.Name;
    public string Description => Repository.Description;
    public bool IsOfficial => Repository.IsOfficial;
    public string StarsText => Strings.Hub_Stars.Fmt(CountText.Short(Repository.Stars));
    public string PullsText => Strings.Hub_Pulls.Fmt(CountText.Short(Repository.Pulls));
}
