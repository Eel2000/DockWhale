namespace DockerWinServer.Tests;

public sealed class RegistryTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"dws-reg-{Guid.NewGuid():N}.dat");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Theory]
    [InlineData("nginx", "docker.io")]
    [InlineData("library/nginx", "docker.io")]
    [InlineData("myuser/app", "docker.io")]
    [InlineData("mcr.microsoft.com/windows/servercore", "mcr.microsoft.com")]
    [InlineData("registry.local:5000/team/app", "registry.local:5000")]
    [InlineData("localhost:5000/app", "localhost:5000")]
    [InlineData("MyReg.azurecr.io/app", "myreg.azurecr.io")]
    public void An_image_belongs_to_the_registry_named_in_its_first_part(string repository, string server)
        => Assert.Equal(server, RegistryNames.ServerFor(repository));

    [Theory]
    [InlineData("", "docker.io")]
    [InlineData("https://index.docker.io/v1/", "docker.io")]
    [InlineData("Docker.IO", "docker.io")]
    [InlineData("registry-1.docker.io", "docker.io")]
    [InlineData("https://ghcr.io/", "ghcr.io")]
    [InlineData("MyReg.azurecr.io/", "myreg.azurecr.io")]
    public void One_spelling_per_registry(string typed, string normalized)
        => Assert.Equal(normalized, RegistryNames.Normalize(typed));

    [Fact]
    public void Saved_sign_ins_come_back_and_are_found_by_any_spelling()
    {
        var store = new RegistryStore(_file);
        store.Upsert(new RegistryLogin("https://index.docker.io/v1/", "eliezer", "s3cret-token"));
        store.Upsert(new RegistryLogin("ghcr.io", "eel", "ghp_abc"));

        var again = new RegistryStore(_file);
        Assert.Equal(2, again.Load().Count);
        Assert.Equal("eliezer", again.Find("docker.io")?.Username);
        Assert.Equal("s3cret-token", again.Find("Docker.io")?.Secret);
        Assert.Null(again.Find("quay.io"));
    }

    [Fact]
    public void Signing_in_again_replaces_the_old_entry_and_sign_out_removes_it()
    {
        var store = new RegistryStore(_file);
        store.Upsert(new RegistryLogin("ghcr.io", "a", "1"));
        store.Upsert(new RegistryLogin("ghcr.io", "b", "2"));
        Assert.Equal("b", Assert.Single(store.Load()).Username);

        store.Remove("https://ghcr.io");
        Assert.Empty(store.Load());
    }

    [Fact]
    public void The_file_never_contains_the_secret_in_plain_text()
    {
        var store = new RegistryStore(_file);
        store.Upsert(new RegistryLogin("ghcr.io", "eel", "very-secret-value-123"));

        var raw = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(_file));
        Assert.DoesNotContain("very-secret-value-123", raw);
        Assert.DoesNotContain("ghcr.io", raw);
    }

    [Fact]
    public void A_missing_or_corrupt_file_means_signed_out_not_a_crash()
    {
        var store = new RegistryStore(_file);
        Assert.Empty(store.Load());

        File.WriteAllBytes(_file, [1, 2, 3, 4]);
        Assert.Empty(store.Load());
    }

    [Fact]
    public void The_engine_gets_docker_hubs_legacy_address_and_other_registries_their_own()
    {
        Assert.Equal("https://index.docker.io/v1/", DockerService.ToAuth(new RegistryLogin("docker.io", "u", "p")).ServerAddress);
        Assert.Equal("ghcr.io", DockerService.ToAuth(new RegistryLogin("ghcr.io", "u", "p")).ServerAddress);
        Assert.Null(DockerService.ToAuth(null).Username);
    }
}
