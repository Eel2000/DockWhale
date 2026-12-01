namespace DockerWinServer.Tests;

/// <summary>Trimmed copies of real Docker Hub responses.</summary>
public static class HubSamples
{
    public const string Search = """
        {"count":12491,"next":"https://hub.docker.com/v2/search/repositories/?page=2&page_size=2&query=rabbitmq","previous":"","results":[
        {"repo_name":"rabbitmq","short_description":"RabbitMQ is an open source multi-protocol messaging broker.","star_count":5375,"pull_count":3933520518,"repo_owner":"","is_automated":false,"is_official":true},
        {"repo_name":"micdenny/rabbitmq-windows","short_description":"RabbitMQ for Windows","star_count":18,"pull_count":223345,"repo_owner":"","is_automated":false,"is_official":false}]}
        """;

    /// <summary>Tags of micdenny/rabbitmq-windows: Server 2022 only, and one attestation entry that must be ignored.</summary>
    public const string WindowsTags = """
        {"count":58,"next":"https://hub.docker.com/v2/repositories/micdenny/rabbitmq-windows/tags?page=2","previous":null,"results":[
        {"name":"3.6.12-servercore-ltsc2022","full_size":2395265428,"last_updated":"2025-04-22T09:53:41.811363Z",
         "images":[{"architecture":"amd64","os":"windows","os_version":"10.0.20348.3328","size":2395265428},{"architecture":"unknown","os":"unknown","os_version":null,"size":1000}]},
        {"name":"3.6.9-ltsc2019","full_size":2100000000,"last_updated":"2024-01-02T09:00:00Z",
         "images":[{"architecture":"amd64","os":"windows","os_version":"10.0.17763.5329","size":2100000000}]},
        {"name":"multi","full_size":3000000000,"last_updated":"2025-01-01T00:00:00Z",
         "images":[{"architecture":"amd64","os":"windows","os_version":"10.0.17763.1","size":1},{"architecture":"amd64","os":"windows","os_version":"10.0.20348.1","size":2}]}]}
        """;

    public const string LinuxTags = """
        {"count":1462,"next":null,"previous":null,"results":[
        {"name":"latest","full_size":94799363,"last_updated":"2026-11-24T23:53:20Z",
         "images":[{"architecture":"amd64","os":"linux","os_version":null,"size":94799363},{"architecture":"arm64","os":"linux","os_version":null,"size":80000000}]}]}
        """;
}
