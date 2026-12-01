using System.Net;

namespace DockerWinServer.Tests;

/// <summary>Docker Hub work must never hold up the window: it runs in the background and only the answer comes back to the UI.</summary>
public sealed class DockerHubResponsivenessTests
{
    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition(), "timed out waiting");
    }

    [Fact]
    public void Creating_the_view_model_leaves_no_operation_open_on_the_ui_context()
    {
        // Regression: ObserveOn(SynchronizationContext) keeps an operation open until the subscription ends, which made
        // xUnit's context wait forever and the test process never exit (seen as a hung release build).
        var ui = new RecordingSyncContext();
        var original = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            var vm = new DockerHubViewModel(new DockerHubClient(new FakeHubHandler(new())), () => 17763, _ => { });
            vm.Query = "x";

            Assert.Equal(0, ui.OpenOperations);
            vm.Dispose();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(original);
        }
    }

    [Fact]
    public async Task Search_returns_at_once_and_the_answer_arrives_later()
    {
        var handler = new SlowHubHandler(HubSamples.Search);
        var vm = new DockerHubViewModel(new DockerHubClient(handler), () => 17763, _ => { });
        vm.Query = "rabbitmq";

        vm.SearchCommand.Execute(null);

        // Docker Hub has not answered, yet the call has returned and the form shows that it is working.
        Assert.True(vm.IsSearching);
        Assert.Empty(vm.Results);
        Assert.False(vm.SearchCommand.CanExecute(null));

        await Until(() => handler.Requests == 1);   // the request runs on a background thread
        handler.Release();
        await Until(() => !vm.IsSearching);

        Assert.Equal(2, vm.Results.Count);
        Assert.True(vm.SearchCommand.CanExecute(null));
    }

    [Fact]
    public void The_answer_is_handed_to_the_ui_thread_before_it_is_shown()
    {
        var ui = new RecordingSyncContext();
        var original = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            var handler = new FakeHubHandler(new() { ["search/repositories"] = (HttpStatusCode.OK, HubSamples.Search) });
            var vm = new DockerHubViewModel(new DockerHubClient(handler), () => 17763, _ => { });
            vm.Query = "rabbitmq";

            vm.SearchCommand.Execute(null);
            // A blocking wait, on purpose: an await here would resume on the fake UI context, which only runs when pumped.
            Assert.True(SpinWait.SpinUntil(() => ui.Pending > 0, TimeSpan.FromSeconds(5)), "no result was posted to the UI");

            Assert.Empty(vm.Results);            // nothing is applied from the background thread
            Assert.True(vm.IsSearching);

            ui.Pump();                           // the UI thread picks it up

            Assert.Equal(2, vm.Results.Count);
            Assert.False(vm.IsSearching);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(original);
        }
    }

    [Fact]
    public async Task Tags_also_load_in_the_background()
    {
        var handler = new SlowHubHandler(HubSamples.WindowsTags);
        var vm = new DockerHubViewModel(new DockerHubClient(handler), () => 17763, _ => { });
        vm.Selected = new HubRepoRow(new HubRepository("micdenny/rabbitmq-windows", "", 0, 0, false));

        Assert.True(vm.IsLoadingTags);          // selecting returned at once
        Assert.Empty(vm.Tags);

        await Until(() => handler.Requests == 1);
        handler.Release();
        await Until(() => !vm.IsLoadingTags);

        Assert.NotEmpty(vm.Tags);
    }

    [Fact]
    public async Task Choosing_nothing_cancels_a_tag_request_still_running()
    {
        var handler = new SlowHubHandler(HubSamples.WindowsTags);
        var vm = new DockerHubViewModel(new DockerHubClient(handler), () => 17763, _ => { });
        vm.Selected = new HubRepoRow(new HubRepository("micdenny/rabbitmq-windows", "", 0, 0, false));
        await Until(() => handler.Requests == 1);

        vm.Selected = null;
        handler.Release();
        await Task.Delay(200);

        Assert.Empty(vm.Tags);                  // the late answer was dropped
        Assert.False(vm.IsLoadingTags);
        Assert.False(vm.ShowTags);
    }
}
