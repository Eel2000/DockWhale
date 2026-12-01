namespace DockerWinServer.Tests;

public sealed class HubResponseParserTests
{
    [Fact]
    public void Search_results_are_read_with_their_counts_and_official_flag()
    {
        var page = HubResponseParser.ParseSearch(HubSamples.Search);

        Assert.Equal(12491, page.Total);
        Assert.True(page.HasMore);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal("rabbitmq", page.Items[0].Name);
        Assert.True(page.Items[0].IsOfficial);
        Assert.Equal(3933520518, page.Items[0].Pulls);
        Assert.Equal("micdenny/rabbitmq-windows", page.Items[1].Name);
        Assert.False(page.Items[1].IsOfficial);
    }

    [Fact]
    public void Official_images_live_under_library_in_the_api()
    {
        var page = HubResponseParser.ParseSearch(HubSamples.Search);
        Assert.Equal("library/rabbitmq", page.Items[0].ApiPath);
        Assert.Equal("micdenny/rabbitmq-windows", page.Items[1].ApiPath);
    }

    [Fact]
    public void Tags_carry_their_platforms_and_skip_attestation_entries()
    {
        var page = HubResponseParser.ParseTags(HubSamples.WindowsTags);

        Assert.True(page.HasMore);
        var first = page.Items[0];
        Assert.Equal("3.6.12-servercore-ltsc2022", first.Name);
        var platform = Assert.Single(first.Platforms);   // the "unknown" entry is dropped
        Assert.True(platform.IsWindows);
        Assert.Equal(20348, platform.Build);
        Assert.NotNull(first.UpdatedUtc);
        Assert.Equal(2395265428, first.SizeBytes);
    }

    [Fact]
    public void Linux_platforms_have_no_windows_build()
    {
        var tag = HubResponseParser.ParseTags(HubSamples.LinuxTags).Items.Single();
        Assert.All(tag.Platforms, p => Assert.Null(p.Build));
        Assert.False(HubResponseParser.ParseTags(HubSamples.LinuxTags).HasMore);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"results":[]}""")]
    [InlineData("""{"results":[{"nothing":1}]}""")]
    public void Missing_or_empty_data_gives_an_empty_page_not_a_crash(string json)
    {
        Assert.Empty(HubResponseParser.ParseSearch(json).Items);
        Assert.Empty(HubResponseParser.ParseTags(json).Items);
    }
}
