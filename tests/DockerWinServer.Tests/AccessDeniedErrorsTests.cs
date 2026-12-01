namespace DockerWinServer.Tests;

public sealed class AccessDeniedErrorsTests
{
    [Fact]
    public void A_denied_connection_from_a_non_elevated_app_says_to_run_as_administrator()
    {
        var text = AccessDeniedErrors.Describe(new UnauthorizedAccessException("Access to the path is denied."), runningAsAdministrator: false);

        Assert.NotNull(text);
        Assert.Contains("administrator", text);
        Assert.Contains("Restart", text);
    }

    [Fact]
    public void A_denial_even_as_administrator_points_at_the_engines_group_setting()
    {
        var text = AccessDeniedErrors.Describe(new UnauthorizedAccessException(), runningAsAdministrator: true);

        Assert.NotNull(text);
        Assert.Contains("daemon.json", text);
        Assert.DoesNotContain("Restart it as administrator", text);
    }

    [Fact]
    public void A_restart_is_offered_only_when_it_could_help()
    {
        var denied = new UnauthorizedAccessException();

        Assert.True(AccessDeniedErrors.OffersRestart(denied, runningAsAdministrator: false));
        Assert.False(AccessDeniedErrors.OffersRestart(denied, runningAsAdministrator: true));
        Assert.False(AccessDeniedErrors.OffersRestart(new InvalidOperationException("engine not running"), runningAsAdministrator: false));
    }

    [Theory]
    [InlineData("Access is denied")]
    [InlineData(@"Access to the path '\\.\pipe\docker_engine' is denied.")]
    public void The_denial_is_found_inside_a_wrapping_exception_by_type_or_message(string message)
    {
        var wrapped = new HttpRequestException("request failed", new IOException(message));
        Assert.True(AccessDeniedErrors.IsAccessDenied(wrapped));

        var typed = new HttpRequestException("request failed", new UnauthorizedAccessException());
        Assert.True(AccessDeniedErrors.IsAccessDenied(typed));
    }

    [Theory]
    [InlineData("The Docker engine is not running.")]
    [InlineData("No response from the Docker engine within 10 seconds.")]
    public void Other_failures_are_not_mistaken_for_a_denial(string message)
    {
        Assert.False(AccessDeniedErrors.IsAccessDenied(new InvalidOperationException(message)));
        Assert.Null(AccessDeniedErrors.Describe(new TimeoutException(message), runningAsAdministrator: false));
    }
}
