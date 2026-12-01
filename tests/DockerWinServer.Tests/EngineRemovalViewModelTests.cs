namespace DockerWinServer.Tests;

public sealed class EngineRemovalViewModelTests
{
    private sealed class Calls
    {
        public bool? DeleteData;
        public int Removed;
        public int AfterRemoved;
        public CancellationToken Token;
    }

    private static EngineRemovalViewModel Create(bool ours, Calls calls, RemovalResult? result = null, Func<Task>? gate = null) => new(
        () => Task.FromResult(ours),
        async (deleteData, _, ct) =>
        {
            calls.DeleteData = deleteData;
            calls.Token = ct;
            calls.Removed++;
            if (gate is not null) await gate();
            return result ?? new RemovalResult(true, "removed");
        },
        () =>
        {
            calls.AfterRemoved++;
            return Task.CompletedTask;
        });

    [Fact]
    public async Task The_button_only_shows_for_an_engine_dockwhale_installed()
    {
        var other = Create(ours: false, new Calls());
        await other.RefreshAsync();
        Assert.False(other.CanRemove);
        Assert.False(other.ShowButton);

        var ours = Create(ours: true, new Calls());
        await ours.RefreshAsync();
        Assert.True(ours.ShowButton);
    }

    [Fact]
    public async Task If_the_check_fails_the_button_stays_hidden()
    {
        var vm = new EngineRemovalViewModel(() => throw new InvalidOperationException("no access"), (_, _, _) => throw new InvalidOperationException(), () => Task.CompletedTask);
        await vm.RefreshAsync();
        Assert.False(vm.CanRemove);
    }

    [Fact]
    public async Task Asking_opens_the_confirmation_with_data_deletion_off()
    {
        var vm = Create(true, new Calls());
        await vm.RefreshAsync();
        vm.DeleteData = true;   // left over from an earlier time

        vm.AskCommand.Execute(null);

        Assert.True(vm.IsConfirming);
        Assert.False(vm.DeleteData);
        Assert.False(vm.ShowButton);
    }

    [Fact]
    public void Nothing_can_be_asked_for_when_the_engine_is_not_ours()
    {
        var vm = Create(false, new Calls());
        vm.AskCommand.Execute(null);
        Assert.False(vm.IsConfirming);
    }

    [Fact]
    public async Task Cancel_closes_the_confirmation_without_removing_anything()
    {
        var calls = new Calls();
        var vm = Create(true, calls);
        await vm.RefreshAsync();
        vm.AskCommand.Execute(null);

        vm.CancelCommand.Execute(null);

        Assert.False(vm.IsConfirming);
        Assert.Equal(0, calls.Removed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirming_passes_the_data_choice_and_tells_the_app_the_engine_is_gone(bool deleteData)
    {
        var calls = new Calls();
        var vm = Create(true, calls);
        await vm.RefreshAsync();
        vm.AskCommand.Execute(null);
        vm.DeleteData = deleteData;

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(deleteData, calls.DeleteData);
        Assert.Equal(1, calls.AfterRemoved);
        Assert.True(vm.ResultShowsGood);
        Assert.False(vm.IsConfirming);
        Assert.False(vm.IsRemoving);
    }

    [Fact]
    public async Task A_failure_is_shown_and_the_app_is_not_told_the_engine_is_gone()
    {
        var calls = new Calls();
        var vm = Create(true, calls, new RemovalResult(false, "needs administrator rights"));
        await vm.RefreshAsync();
        vm.AskCommand.Execute(null);

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.ResultShowsBad);
        Assert.Equal("needs administrator rights", vm.ResultText);
        Assert.Equal(0, calls.AfterRemoved);
        Assert.False(vm.IsRemoving);
    }

    [Fact]
    public async Task Cancel_during_the_removal_cancels_it()
    {
        var calls = new Calls();
        var release = new TaskCompletionSource();
        var vm = Create(true, calls, gate: () => release.Task);
        await vm.RefreshAsync();
        vm.AskCommand.Execute(null);

        var running = vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.IsRemoving);
        Assert.False(vm.CanEdit);

        vm.CancelCommand.Execute(null);
        Assert.True(calls.Token.IsCancellationRequested);

        release.SetResult();
        await running;
        Assert.False(vm.IsRemoving);
    }
}
