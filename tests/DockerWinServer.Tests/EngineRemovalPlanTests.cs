namespace DockerWinServer.Tests;

public sealed class EngineRemovalPlanTests
{
    private const string Install = @"C:\Program Files\Docker";

    [Theory]
    [InlineData(@"C:\Program Files\Docker\dockerd.exe", true)]
    [InlineData(@"c:\program files\docker\DOCKERD.EXE", true)]
    [InlineData("\"C:\\Program Files\\Docker\\dockerd.exe\"", true)]
    [InlineData(@"C:\Program Files\Docker\Docker\resources\dockerd.exe", false)]   // Docker Desktop
    [InlineData(@"C:\Mirantis\dockerd.exe", false)]
    [InlineData(@"C:\Program Files\Docker\docker.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_engine_in_our_install_folder_counts_as_ours(string? serviceBinary, bool ours)
        => Assert.Equal(ours, EngineRemovalPlan.IsOurs(serviceBinary, Install));

    [Fact]
    public void The_install_folder_may_be_deleted_when_it_is_docker_directly_under_program_files()
        => Assert.True(EngineRemovalPlan.SafeToDelete(Install, @"C:\Program Files", _ => false));

    [Theory]
    [InlineData(@"C:\Program Files\Other")]
    [InlineData(@"C:\Program Files\Docker\Docker")]
    [InlineData(@"C:\Docker")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\")]
    [InlineData("")]
    public void Any_other_folder_is_never_deleted(string folder)
        => Assert.False(EngineRemovalPlan.SafeToDelete(folder, @"C:\Program Files", _ => false));

    [Fact]
    public void A_docker_desktop_install_inside_the_folder_blocks_the_delete()
        => Assert.False(EngineRemovalPlan.SafeToDelete(Install, @"C:\Program Files", dir => dir.EndsWith(@"Docker\Docker")));

    [Fact]
    public void Only_our_entry_is_taken_out_of_the_path()
    {
        var path = @"C:\Windows;C:\Program Files\Docker;C:\Tools;C:\program files\docker\;C:\Program Files\Docker Tools";

        var result = EngineRemovalPlan.RemoveFromPath(path, Install);

        Assert.Equal(@"C:\Windows;C:\Tools;C:\Program Files\Docker Tools", result);
    }

    [Fact]
    public void A_path_without_our_entry_is_left_as_it_was()
        => Assert.Equal(@"C:\Windows;C:\Tools", EngineRemovalPlan.RemoveFromPath(@"C:\Windows;C:\Tools", Install));

    [Theory]
    [InlineData("{ \"group\": \"docker-users\" }", true)]
    [InlineData("{\"group\":\"docker-users\"}", true)]
    [InlineData("{\r\n  \"group\": \"docker-users\"\r\n}", true)]
    [InlineData("{ \"group\": \"docker-users\", \"data-root\": \"D:\\\\docker\" }", false)]   // the user edited it: keep it
    [InlineData("{}", false)]
    [InlineData("", false)]
    public void The_config_file_is_deleted_only_if_it_is_still_exactly_ours(string content, bool ours)
        => Assert.Equal(ours, EngineRemovalPlan.IsDefaultDaemonJson(content));
}
