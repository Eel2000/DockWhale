namespace DockerWinServer.Core.Dto;

/// <summary>One search hit on Docker Hub.</summary>
/// <param name="Name">As Docker Hub writes it: "rabbitmq" for an official image, "micdenny/rabbitmq-windows" otherwise.</param>
public sealed record HubRepository(string Name, string Description, int Stars, long Pulls, bool IsOfficial)
{
    /// <summary>The path the Hub API uses: official images live under "library/".</summary>
    public string ApiPath => Name.Contains('/') ? Name : "library/" + Name;
}
