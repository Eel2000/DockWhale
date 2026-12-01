namespace DockerWinServer.Tests;

public sealed class ElevationPolicyTests
{
    [Fact]
    public void An_app_without_rights_relaunches_itself_elevated()
        => Assert.True(ElevationPolicy.ShouldRelaunch(isAdministrator: false, debuggerAttached: false, args: []));

    [Fact]
    public void An_elevated_app_does_not_relaunch()
        => Assert.False(ElevationPolicy.ShouldRelaunch(isAdministrator: true, debuggerAttached: false, args: []));

    [Fact]
    public void A_debugger_is_never_cut_off_by_a_relaunch()
        => Assert.False(ElevationPolicy.ShouldRelaunch(isAdministrator: false, debuggerAttached: true, args: []));

    [Theory]
    [InlineData("--elevated")]
    [InlineData("--ELEVATED")]
    public void The_elevated_copy_never_relaunches_again_so_declining_does_not_loop(string marker)
        => Assert.False(ElevationPolicy.ShouldRelaunch(isAdministrator: false, debuggerAttached: false, args: ["--install-compose", marker]));

    [Fact]
    public void The_elevated_copy_gets_the_same_arguments_plus_the_marker()
    {
        var result = ElevationPolicy.RelaunchArguments(@"C:\app\DockWhale.exe", null, ["--install-compose", "--name", "two words"]);

        Assert.Equal("--install-compose --name \"two words\" --elevated", result);
    }

    [Fact]
    public void The_marker_is_not_added_twice()
        => Assert.Equal("--elevated", ElevationPolicy.RelaunchArguments(@"C:\app\DockWhale.exe", null, ["--elevated"]));

    [Fact]
    public void Started_through_the_dotnet_host_the_assembly_is_named_again()
    {
        var plain = ElevationPolicy.RelaunchArguments(@"C:\Program Files\dotnet\dotnet.exe", @"C:\src\bin\DockWhale.dll", ["--x"]);
        var spaced = ElevationPolicy.RelaunchArguments(@"C:\Program Files\dotnet\dotnet.exe", @"C:\My Src\bin\DockWhale.dll", ["--x"]);

        Assert.Equal(@"C:\src\bin\DockWhale.dll --x --elevated", plain);
        Assert.Equal(@"""C:\My Src\bin\DockWhale.dll"" --x --elevated", spaced);   // quoted when it has spaces
    }

    [Fact]
    public void A_normal_exe_does_not_repeat_its_own_path()
        => Assert.DoesNotContain("DockWhale.dll", ElevationPolicy.RelaunchArguments(@"C:\app\DockWhale.exe", @"C:\app\DockWhale.dll", []));
}
