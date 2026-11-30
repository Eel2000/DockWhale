using DockerWinServer.App.ViewModels;
using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class ComposeViewModelTests
{
    private static ComposeViewModel Create() => new(() => "", () => Task.CompletedTask);

    [Fact]
    public void Install_becomes_available_as_soon_as_compose_is_detected_missing()
    {
        // Regression: InstallCommand was not re-evaluated when detection finished, so the
        // "Install Docker Compose" button stayed disabled in the real app.
        var vm = Create();
        Assert.False(vm.InstallCommand.CanExecute(null)); // still checking

        vm.Info = ComposeInfo.Missing("not installed");
        Assert.True(vm.Missing);
        Assert.True(vm.InstallCommand.CanExecute(null));
    }

    [Fact]
    public void Install_is_unavailable_and_deploy_is_available_once_compose_is_present()
    {
        var vm = Create();
        vm.Info = new ComposeInfo(true, "2.40.3", null);

        Assert.True(vm.Available);
        Assert.False(vm.InstallCommand.CanExecute(null));
        Assert.True(vm.DeployCommand.CanExecute(null));
    }

    [Fact]
    public void Deploy_is_unavailable_while_compose_is_missing()
    {
        var vm = Create();
        vm.Info = ComposeInfo.Missing("not installed");

        Assert.False(vm.DeployCommand.CanExecute(null));
    }

    [Fact]
    public void Status_text_follows_detection()
    {
        var vm = Create();
        Assert.Equal(DockerWinServer.Core.Resources.Strings.Compose_Status_Checking, vm.StatusText);

        vm.Info = new ComposeInfo(true, "2.40.3", null);
        Assert.Contains("2.40.3", vm.StatusText);
    }
}
