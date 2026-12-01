using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class ComposeTests
{
    [Fact]
    public void ParseChecksum_reads_the_published_sha256_line()
    {
        const string line = "7a0e8c884521adfb5dbf7c6250f89172cd7f5cb68ce284c401cc3fe1a116f988 *docker-compose-windows-x86_64.exe";
        Assert.Equal("7a0e8c884521adfb5dbf7c6250f89172cd7f5cb68ce284c401cc3fe1a116f988", ComposeInstaller.ParseChecksum(line));
    }

    [Theory]
    [InlineData("<html>404 not found</html>")]
    [InlineData("")]
    [InlineData("tooshort abc123")]
    public void ParseChecksum_rejects_anything_that_is_not_a_sha256(string content)
        => Assert.Null(ComposeInstaller.ParseChecksum(content));

    // A trimmed copy of the shape GitHub returns for /releases/latest.
    private const string ReleaseJson = """
        {
          "tag_name": "v9.9.9",
          "assets": [
            { "name": "docker-compose-linux-x86_64",
              "browser_download_url": "https://github.com/docker/compose/releases/download/v9.9.9/docker-compose-linux-x86_64" },
            { "name": "docker-compose-windows-x86_64.exe",
              "browser_download_url": "https://github.com/docker/compose/releases/download/v9.9.9/docker-compose-windows-x86_64.exe",
              "digest": "sha256:7a0e8c884521adfb5dbf7c6250f89172cd7f5cb68ce284c401cc3fe1a116f988" },
            { "name": "docker-compose-windows-x86_64.exe.sha256",
              "browser_download_url": "https://github.com/docker/compose/releases/download/v9.9.9/docker-compose-windows-x86_64.exe.sha256" },
            { "name": "docker-compose-windows-aarch64.exe",
              "browser_download_url": "https://github.com/docker/compose/releases/download/v9.9.9/docker-compose-windows-aarch64.exe" }
          ]
        }
        """;

    [Fact]
    public void PickRelease_chooses_the_windows_build_for_this_architecture_and_its_checksum()
    {
        var release = ComposeInstaller.PickRelease(ReleaseJson, System.Runtime.InteropServices.Architecture.X64);

        Assert.NotNull(release);
        Assert.Equal("v9.9.9", release.Tag);
        Assert.Equal("docker-compose-windows-x86_64.exe", release.AssetName);
        Assert.EndsWith("/v9.9.9/docker-compose-windows-x86_64.exe", release.DownloadUrl);
        Assert.EndsWith("/v9.9.9/docker-compose-windows-x86_64.exe.sha256", release.ChecksumUrl);
        Assert.Equal("7a0e8c884521adfb5dbf7c6250f89172cd7f5cb68ce284c401cc3fe1a116f988", release.Digest);
    }

    [Fact]
    public void PickRelease_picks_the_arm_build_on_arm()
    {
        var release = ComposeInstaller.PickRelease(ReleaseJson, System.Runtime.InteropServices.Architecture.Arm64);

        Assert.Equal("docker-compose-windows-aarch64.exe", release?.AssetName);
        Assert.Null(release?.ChecksumUrl); // this release publishes no checksum for it: the installer will refuse
        Assert.Null(release?.Digest);
    }

    [Fact]
    public void PickRelease_returns_null_for_an_architecture_without_a_windows_build()
        => Assert.Null(ComposeInstaller.PickRelease(ReleaseJson, System.Runtime.InteropServices.Architecture.X86));

    [Fact]
    public void PickRelease_ignores_assets_hosted_outside_the_repository_releases()
    {
        const string json = """
            { "tag_name": "v1", "assets": [
              { "name": "docker-compose-windows-x86_64.exe",
                "browser_download_url": "https://evil.example.com/docker-compose-windows-x86_64.exe" } ] }
            """;
        Assert.Null(ComposeInstaller.PickRelease(json, System.Runtime.InteropServices.Architecture.X64));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "tag_name": "v1", "assets": [] }""")]
    [InlineData("""{ "tag_name": "v1", "assets": "nope" }""")]
    public void PickRelease_returns_null_when_there_is_nothing_to_download(string json)
        => Assert.Null(ComposeInstaller.PickRelease(json, System.Runtime.InteropServices.Architecture.X64));

    [Fact]
    public void PickRelease_does_not_pin_a_version_so_any_release_tag_works()
    {
        var json = ReleaseJson.Replace("v9.9.9", "v123.4.5");
        Assert.Equal("v123.4.5", ComposeInstaller.PickRelease(json, System.Runtime.InteropServices.Architecture.X64)?.Tag);
    }

    [Fact]
    public void ParseList_reads_compose_ls_json_and_sorts_by_name()
    {
        const string json = """
            [{"Name":"web","Status":"running(2)","ConfigFiles":"C:\\apps\\web\\compose.yml"},
             {"Name":"db","Status":"exited(1)","ConfigFiles":"C:\\apps\\db\\compose.yml"}]
            """;
        var stacks = ComposeService.ParseList(json);

        Assert.Equal(["db", "web"], stacks.Select(s => s.Name));
        Assert.False(stacks[0].IsRunning);
        Assert.True(stacks[1].IsRunning);
        Assert.Equal(@"C:\apps\web\compose.yml", stacks[1].ConfigFiles);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void ParseList_tolerates_empty_or_unexpected_json(string json)
        => Assert.Empty(ComposeService.ParseList(json));

    [Theory]
    [InlineData("npipe://./pipe/docker_engine", null)]
    [InlineData("", null)]
    [InlineData("npipe://./pipe/other", "npipe:////./pipe/other")]
    [InlineData("tcp://10.0.0.5:2376", "tcp://10.0.0.5:2376")]
    public void ToDockerHost_converts_endpoints_for_the_docker_cli(string endpoint, string? expected)
        => Assert.Equal(expected, ComposeService.ToDockerHost(endpoint));

    [Fact]
    public void PickLatestZip_compares_versions_numerically_not_alphabetically()
        => Assert.Equal("docker-27.10.0.zip",
            EngineInstaller.PickLatestZip("docker-9.9.9.zip docker-27.5.1.zip docker-27.10.0.zip docker-27.9.9.zip"));

    [Fact]
    public void PickLatestZip_returns_null_when_nothing_matches()
        => Assert.Null(EngineInstaller.PickLatestZip("<html>no archives here</html>"));

    // Shape of the real download.docker.com listing: plain, revision, engine/cli split and checksum files.
    private const string Listing = """
        <a href="docker-29.4.2-2.zip">x</a> <a href="docker-29.9.3.zip">x</a>
        <a href="docker-29.10.1.zip">x</a> <a href="docker-29.10.1.zip.sha256">x</a>
        <a href="docker-engine_29.10.1.zip">x</a> <a href="docker-engine_29.10.1.zip.sha256">x</a>
        """;

    [Fact]
    public void The_latest_plain_zip_is_picked_from_the_real_listing_shape()
        => Assert.Equal("docker-29.10.1.zip", EngineInstaller.PickLatestZip(Listing));

    [Fact]
    public void A_checksum_is_required_only_when_the_listing_offers_one()
    {
        Assert.True(EngineInstaller.HasChecksum(Listing, "docker-29.10.1.zip"));
        Assert.False(EngineInstaller.HasChecksum(Listing, "docker-29.9.3.zip"));
    }
}
