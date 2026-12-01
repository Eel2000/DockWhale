using System.Net;

namespace DockerWinServer.Tests;

public sealed class DockerHubClientTests
{
    private static DockerHubClient Client(FakeHubHandler handler) => new(handler);

    [Fact]
    public async Task Search_asks_the_hub_for_the_escaped_query()
    {
        var handler = new FakeHubHandler(new() { ["search/repositories"] = (HttpStatusCode.OK, HubSamples.Search) });

        var page = await Client(handler).SearchAsync("rabbit mq & co");

        Assert.Equal(2, page.Items.Count);
        var url = Assert.Single(handler.Requests);
        Assert.Contains("query=rabbit%20mq%20%26%20co", url);
        Assert.Contains("page_size=25", url);
    }

    [Fact]
    public async Task Tags_of_an_official_image_are_asked_for_under_library()
    {
        var handler = new FakeHubHandler(new() { ["/tags"] = (HttpStatusCode.OK, HubSamples.LinuxTags) });

        await Client(handler).GetTagsAsync(new HubRepository("rabbitmq", "", 0, 0, true));

        Assert.Contains("/repositories/library/rabbitmq/tags", Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task Tags_of_a_user_image_use_its_own_path_and_the_requested_page()
    {
        var handler = new FakeHubHandler(new() { ["/tags"] = (HttpStatusCode.OK, HubSamples.WindowsTags) });

        await Client(handler).GetTagsAsync(new HubRepository("micdenny/rabbitmq-windows", "", 0, 0, false), page: 3);

        var url = Assert.Single(handler.Requests);
        Assert.Contains("/repositories/micdenny/rabbitmq-windows/tags", url);
        Assert.Contains("page=3", url);
    }

    [Fact]
    public async Task Too_many_requests_is_explained_as_a_wait()
    {
        var handler = new FakeHubHandler(new() { ["search"] = (HttpStatusCode.TooManyRequests, "{}") });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Client(handler).SearchAsync("x"));

        Assert.Contains("limiting", ex.Message);
    }

    [Fact]
    public async Task Another_error_status_names_the_code()
    {
        var handler = new FakeHubHandler(new() { ["search"] = (HttpStatusCode.BadGateway, "{}") });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Client(handler).SearchAsync("x"));

        Assert.Contains("502", ex.Message);
    }

    [Fact]
    public async Task No_connection_is_explained_in_plain_words()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new DockerHubClient(new ThrowingHandler()).SearchAsync("x"));

        Assert.Contains("internet", ex.Message);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("no route to host");
    }
}
