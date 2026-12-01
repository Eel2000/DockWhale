using System.Net;

namespace DockerWinServer.Tests;

public sealed class DockerHubViewModelTests
{
    private static (DockerHubViewModel Vm, List<string> Pulled) Create(int? hostBuild, string tagsJson = HubSamples.WindowsTags)
    {
        var handler = new FakeHubHandler(new()
        {
            ["search/repositories"] = (HttpStatusCode.OK, HubSamples.Search),
            ["/tags"] = (HttpStatusCode.OK, tagsJson),
        });
        var pulled = new List<string>();
        return (new DockerHubViewModel(new DockerHubClient(handler), () => hostBuild, pulled.Add), pulled);
    }

    private static async Task<DockerHubViewModel> SearchAndSelect(DockerHubViewModel vm, string repo = "micdenny/rabbitmq-windows")
    {
        vm.Query = "rabbitmq";
        await Search(vm);
        vm.Selected = vm.Results.Single(r => r.Name == repo);
        await WaitForTags(vm);
        return vm;
    }

    /// <summary>Starts a search the way the button does (it returns at once) and waits for the answer.</summary>
    private static async Task Search(DockerHubViewModel vm)
    {
        vm.SearchCommand.Execute(null);
        await Until(() => !vm.IsSearching);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition(), "timed out waiting for the Docker Hub view model");
    }

    private static async Task WaitForTags(DockerHubViewModel vm)
    {
        for (var i = 0; i < 100 && (vm.IsLoadingTags || (vm.Tags.Count == 0 && !vm.ShowNoRunnable && !vm.ShowNoTags && !vm.HasTagsError)); i++)
            await Task.Delay(20);
    }

    [Fact]
    public void Search_needs_some_text()
    {
        var (vm, _) = Create(17763);
        Assert.False(vm.SearchCommand.CanExecute(null));
        vm.Query = "iis";
        Assert.True(vm.SearchCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_search_fills_the_list_and_says_how_many_exist()
    {
        var (vm, _) = Create(17763);
        vm.Query = "rabbitmq";

        await Search(vm);

        Assert.Equal(2, vm.Results.Count);
        Assert.True(vm.HasResults);
        Assert.Contains("12", vm.StatusText);
        Assert.False(vm.IsSearching);
    }

    [Fact]
    public async Task Choosing_an_image_lists_only_the_tags_that_can_run_here()
    {
        var (vm, _) = Create(17763);
        await SearchAndSelect(vm);

        // 2019 tag runs, "multi" has a 2019 build, the 2022-only tag is too new.
        Assert.Equal(["3.6.9-ltsc2019", "multi"], vm.Tags.Select(t => t.Name).Order().ToArray());
        Assert.All(vm.Tags, t => Assert.True(t.IsRunsHere));
    }

    [Fact]
    public async Task Unticking_the_box_shows_every_tag_with_its_verdict()
    {
        var (vm, _) = Create(17763);
        await SearchAndSelect(vm);

        vm.OnlyRunnable = false;

        Assert.Equal(3, vm.Tags.Count);
        var tooNew = vm.Tags.Single(t => t.Name.EndsWith("ltsc2022"));
        Assert.True(tooNew.IsTooNew);
        Assert.Equal("Too new for this server", tooNew.RunsText);
    }

    [Fact]
    public async Task An_older_server_image_on_a_newer_host_needs_hyperv_but_is_still_listed()
    {
        var (vm, _) = Create(26100);
        await SearchAndSelect(vm);

        Assert.Equal(3, vm.Tags.Count);
        Assert.All(vm.Tags, t => Assert.True(t.IsNeedsHyperV));
    }

    [Fact]
    public async Task When_nothing_can_run_here_it_says_so_instead_of_an_empty_list()
    {
        var (vm, _) = Create(14393);   // Server 2016: every tag is newer
        await SearchAndSelect(vm);

        Assert.Empty(vm.Tags);
        Assert.True(vm.ShowNoRunnable);

        vm.OnlyRunnable = false;
        Assert.Equal(3, vm.Tags.Count);
        Assert.False(vm.ShowNoRunnable);
    }

    [Fact]
    public async Task Without_a_known_host_every_tag_is_listed()
    {
        var (vm, _) = Create(null);
        await SearchAndSelect(vm);

        Assert.Equal(3, vm.Tags.Count);
        Assert.All(vm.Tags, t => Assert.True(t.IsUnknown));
    }

    [Fact]
    public async Task Linux_only_images_are_marked_and_hidden_by_the_filter()
    {
        var (vm, _) = Create(17763, HubSamples.LinuxTags);
        await SearchAndSelect(vm, "rabbitmq");
        Assert.True(vm.ShowNoRunnable);

        vm.OnlyRunnable = false;
        Assert.True(vm.Tags.Single().IsLinux);
    }

    [Fact]
    public async Task Pulling_a_tag_hands_repository_and_tag_to_the_pull_panel()
    {
        var (vm, pulled) = Create(17763);
        await SearchAndSelect(vm);

        vm.PullTagCommand.Execute(vm.Tags.Single(t => t.Name == "3.6.9-ltsc2019"));

        Assert.Equal(["micdenny/rabbitmq-windows:3.6.9-ltsc2019"], pulled);
    }

    [Fact]
    public async Task An_official_image_is_pulled_by_its_short_name()
    {
        var (vm, pulled) = Create(17763, HubSamples.LinuxTags);
        await SearchAndSelect(vm, "rabbitmq");
        vm.OnlyRunnable = false;

        vm.PullTagCommand.Execute(vm.Tags.Single());

        Assert.Equal(["rabbitmq:latest"], pulled);
    }

    [Fact]
    public async Task A_failed_search_shows_the_reason_and_leaves_the_box_usable()
    {
        var handler = new FakeHubHandler(new() { ["search"] = (HttpStatusCode.TooManyRequests, "{}") });
        var vm = new DockerHubViewModel(new DockerHubClient(handler), () => 17763, _ => { });
        vm.Query = "x";

        await Search(vm);

        Assert.True(vm.StatusShowsBad);
        Assert.False(vm.IsSearching);
        Assert.True(vm.SearchCommand.CanExecute(null));
    }
}
