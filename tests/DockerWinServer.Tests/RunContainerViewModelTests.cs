namespace DockerWinServer.Tests;

public sealed class RunContainerViewModelTests
{
    private static RunContainerViewModel Create() => new(new DockerService(), () => Task.CompletedTask);

    [Fact]
    public void Run_needs_an_image_name()
    {
        var vm = Create();
        Assert.False(vm.RunCommand.CanExecute(null));

        vm.Image = "nginx";

        Assert.True(vm.RunCommand.CanExecute(null));
    }

    [Fact]
    public void Opening_from_an_image_fills_it_in_and_clears_the_last_result()
    {
        var vm = Create();
        vm.Open("nginx:1.27");
        Assert.True(vm.IsOpen);
        Assert.Equal("nginx:1.27", vm.Image);
        Assert.False(vm.HasResult);
    }

    [Fact]
    public async Task Bad_input_is_reported_without_calling_the_engine()
    {
        var vm = Create();
        vm.Image = "nginx";
        vm.Ports = "not-a-port";
        vm.Env = "novariable";

        await vm.RunCommand.ExecuteAsync(null);

        Assert.True(vm.ResultShowsBad);
        Assert.Contains("not-a-port", vm.ResultText);
        Assert.Contains("novariable", vm.ResultText);
        Assert.False(vm.IsRunning);
    }

    [Fact]
    public async Task A_valid_form_that_cannot_reach_an_engine_fails_with_a_message_not_a_crash()
    {
        var vm = Create();
        vm.Image = "nginx";

        await vm.RunCommand.ExecuteAsync(null);   // no engine is connected in tests

        Assert.True(vm.ResultShowsBad);
        Assert.False(vm.IsRunning);
        Assert.True(vm.RunCommand.CanExecute(null));
    }

    [Fact]
    public void The_choice_lists_line_up_with_the_modes_they_stand_for()
    {
        var vm = Create();
        Assert.Equal(Enum.GetValues<RestartMode>().Length, vm.RestartChoices.Count);
        Assert.Equal(Enum.GetValues<IsolationMode>().Length, vm.IsolationChoices.Count);
    }
}
