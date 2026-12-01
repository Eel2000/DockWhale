using DockerWinServer.App.ViewModels;
using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class ImagePullTests
{
    [Theory]
    [InlineData("nginx", "nginx", "latest")]
    [InlineData("nginx:1.27", "nginx", "1.27")]
    [InlineData("  Nginx:Alpine ", "nginx", "Alpine")]
    [InlineData("mcr.microsoft.com/windows/servercore:ltsc2022", "mcr.microsoft.com/windows/servercore", "ltsc2022")]
    [InlineData("registry.local:5000/team/app", "registry.local:5000/team/app", "latest")]
    [InlineData("registry.local:5000/team/app:2.1", "registry.local:5000/team/app", "2.1")]
    [InlineData("myorg/my--service:1.0", "myorg/my--service", "1.0")]
    [InlineData("team/foo__bar", "team/foo__bar", "latest")]
    [InlineData("localhost:5000/app", "localhost:5000/app", "latest")]
    public void Image_names_split_into_repository_and_tag(string text, string repository, string tag)
    {
        var r = ImageReference.Parse(text);
        Assert.NotNull(r);
        Assert.Equal(repository, r.Repository);
        Assert.Equal(tag, r.Tag);
    }

    [Fact]
    public void A_digest_is_kept_as_the_tag()
    {
        var digest = "sha256:" + new string('a', 64);
        var r = ImageReference.Parse("nginx@" + digest);
        Assert.NotNull(r);
        Assert.Equal(digest, r.Tag);
        Assert.Equal("nginx@" + digest, r.Display);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two words")]
    [InlineData("/nginx")]
    [InlineData("nginx:")]
    [InlineData("nginx@sha256:short")]
    [InlineData("bad_(name)")]
    [InlineData("team/foo___bar")]
    [InlineData("team//app")]
    public void Text_that_cannot_be_an_image_name_is_rejected(string text) => Assert.Null(ImageReference.Parse(text));

    [Theory]
    [InlineData("ltsc2022", 20348)]
    [InlineData("ltsc2019", 17763)]
    [InlineData("1809", 17763)]
    [InlineData("10.0.0-windowsservercore-ltsc2025", 26100)]
    public void Windows_tags_name_their_build(string tag, int build) => Assert.Equal(build, ImageTags.WindowsBuild(tag));

    [Fact]
    public void Tags_that_do_not_name_a_build_give_no_advice()
    {
        Assert.Null(ImageTags.WindowsBuild("latest"));
        Assert.Equal("", ImageAdvice.ForTag("latest", 20348));
    }

    [Fact]
    public void Tag_advice_follows_the_same_rules_as_the_image_list()
    {
        Assert.Contains("matches", ImageAdvice.ForTag("ltsc2022", 20348));
        Assert.Contains("Hyper-V", ImageAdvice.ForTag("ltsc2019", 20348));
        Assert.Contains("newer", ImageAdvice.ForTag("ltsc2025", 20348));
    }

    [Fact]
    public void Progress_blends_download_and_extraction_across_layers()
    {
        var p = new PullProgress();
        Assert.Equal(0, p.Percent);

        p.Apply("aaaaaaaaaaaa", "Downloading", 50, 100, null);
        p.Apply("bbbbbbbbbbbb", "Downloading", 0, 100, null);
        Assert.Equal(12.5, p.Percent);

        p.Apply("aaaaaaaaaaaa", "Pull complete", 0, 0, null);
        p.Apply("bbbbbbbbbbbb", "Extracting", 50, 100, null);
        Assert.Equal(87.5, p.Percent);
        Assert.Equal(1, p.DoneCount);
        Assert.Equal(2, p.LayerCount);

        p.Apply("bbbbbbbbbbbb", "Pull complete", 0, 0, null);
        Assert.Equal(100, p.Percent);
    }

    [Fact]
    public void Lines_without_a_layer_are_ignored_and_errors_are_returned()
    {
        var p = new PullProgress();
        Assert.Null(p.Apply("", "Pulling from library/nginx", 0, 0, null));
        Assert.Null(p.Apply("1.27", "Pulling from library/nginx", 0, 0, null));
        Assert.Equal(0, p.LayerCount);
        Assert.Equal("boom", p.Apply("aaaaaaaaaaaa", "Downloading", 0, 0, "boom"));
    }

    [Fact]
    public void Layers_already_present_count_as_done()
    {
        var p = new PullProgress();
        p.Apply("aaaaaaaaaaaa", "Already exists", 0, 0, null);
        Assert.Equal(100, p.Percent);
    }

    [Theory]
    [InlineData("manifest for nginx:nope not found: manifest unknown")]
    [InlineData("pull access denied for foo, repository does not exist")]
    public void Registry_not_found_messages_get_a_plain_reason(string raw)
        => Assert.DoesNotContain("manifest", PullErrors.Describe(raw), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Different_failures_get_different_reasons()
    {
        var notFound = PullErrors.Describe("manifest unknown");
        var denied = PullErrors.Describe("unauthorized: authentication required");
        var offline = PullErrors.Describe("dial tcp: lookup registry: no such host");
        Assert.Equal(3, new[] { notFound, denied, offline }.Distinct().Count());
    }

    // ---- the panel ---------------------------------------------------------------------------------------------

    private static PullImageViewModel Panel(int? build = 20348) =>
        new(new DockerService(), () => build, () => Task.CompletedTask, _ => null);

    [Fact]
    public void Pull_needs_a_name_and_the_hint_follows_the_tag()
    {
        var vm = Panel();
        Assert.False(vm.PullCommand.CanExecute(null));

        vm.Name = "mcr.microsoft.com/windows/servercore:ltsc2019";

        Assert.True(vm.PullCommand.CanExecute(null));
        Assert.True(vm.HasHint);
        Assert.True(vm.HintIsBad);   // older build: only runs with Hyper-V isolation

        vm.Name = "mcr.microsoft.com/windows/servercore:ltsc2022";
        Assert.True(vm.HintIsGood);

        vm.Name = "nginx";
        Assert.False(vm.HasHint);
    }

    [Fact]
    public async Task An_invalid_name_is_reported_without_calling_the_engine()
    {
        var vm = Panel();
        vm.Name = "bad name";

        await vm.PullCommand.ExecuteAsync(null);

        Assert.True(vm.ResultShowsBad);
        Assert.False(vm.IsPulling);
    }
}
