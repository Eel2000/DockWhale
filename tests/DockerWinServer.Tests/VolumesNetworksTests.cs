using DockerWinServer.Core;

namespace DockerWinServer.Tests;

public sealed class VolumesNetworksTests
{
    private static ContainerItem Container(string name, params MountItem[] mounts) =>
        new(Guid.NewGuid().ToString("N"), name, "img", "running", "Up", "", DateTime.Now, Mounts: mounts);

    private static MountItem Vol(string name) => new("volume", name, @"D:\docker\volumes\" + name, @"C:\data");
    private static MountItem Bind(string source) => new("bind", "", source, @"C:\inetpub");

    private static IReadOnlyDictionary<string, long> NoSizes => new Dictionary<string, long>();

    [Fact]
    public void Build_attaches_size_and_the_containers_that_use_each_volume()
    {
        var volumes = new[] { new NamedVolume("shop-db-data", @"D:\docker\volumes\shop-db-data", null) };
        var sizes = new Dictionary<string, long> { ["shop-db-data"] = 8_400_000_000 };
        var containers = new[] { Container("shop-db", Vol("shop-db-data")), Container("shop-web") };

        var items = VolumeCatalog.Build(volumes, sizes, containers);

        var v = Assert.Single(items);
        Assert.False(v.IsBind);
        Assert.Equal("shop-db", v.UsedBy);
        Assert.Equal(1, v.UsedByCount);
        Assert.Equal(8_400_000_000, v.SizeBytes);
        Assert.False(v.IsUnused);
    }

    [Fact]
    public void A_named_volume_no_container_mounts_is_unused()
    {
        var items = VolumeCatalog.Build([new NamedVolume("build-cache", @"D:\docker\volumes\build-cache", null)], NoSizes, [Container("a")]);

        Assert.True(items[0].IsUnused);
        Assert.Equal("Not used", items[0].UsedByText);
    }

    [Fact]
    public void Missing_sizes_show_as_not_available_not_zero()
    {
        var items = VolumeCatalog.Build([new NamedVolume("v", "p", null)], NoSizes, []);

        Assert.Null(items[0].SizeBytes);
        Assert.Equal("n/a", items[0].SizeText);
    }

    [Fact]
    public void Bind_mounts_are_found_on_containers_and_listed_once_per_folder()
    {
        var containers = new[]
        {
            Container("iis-legacy", Bind(@"C:\inetpub\legacy")),
            Container("iis-other", Bind(@"c:\INETPUB\legacy")), // same folder, different casing
        };

        var items = VolumeCatalog.Build([], NoSizes, containers);

        var bind = Assert.Single(items);
        Assert.True(bind.IsBind);
        Assert.Equal(@"C:\inetpub\legacy", bind.Name);
        Assert.Equal("iis-legacy, iis-other", bind.UsedBy);
        Assert.Equal(2, bind.UsedByCount);
        Assert.Equal("Bind mount into iis-legacy, iis-other", bind.Location);
        Assert.Equal("Bind mount", bind.TypeText);
    }

    [Fact]
    public void A_bind_mount_is_never_offered_for_deletion()
    {
        var items = VolumeCatalog.Build([], NoSizes, [Container("c", Bind(@"C:\x"))]);
        Assert.False(items[0].IsUnused);
    }

    [Fact]
    public void Volumes_come_first_sorted_by_name_then_bind_mounts()
    {
        var named = new[] { new NamedVolume("zeta", "p", null), new NamedVolume("alpha", "p", null) };
        var items = VolumeCatalog.Build(named, NoSizes, [Container("c", Bind(@"C:\a"))]);

        Assert.Equal(["alpha", "zeta", @"C:\a"], items.Select(i => i.Name));
    }

    [Fact]
    public void Containers_without_mount_information_are_tolerated()
    {
        var plain = new ContainerItem("id", "plain", "img", "running", "Up", "", DateTime.Now); // Mounts == null
        var items = VolumeCatalog.Build([new NamedVolume("v", "p", null)], NoSizes, [plain]);

        Assert.True(items[0].IsUnused);
    }

    [Theory]
    [InlineData("shop-net", "shop-stack", null, "Created by Compose: shop-stack")]
    [InlineData("nat", null, null, "Default network")]
    [InlineData("none", null, null, "Default network")]
    [InlineData("transparent-lan", null, "Ethernet 2", "Bound to Ethernet 2")]
    [InlineData("custom", null, null, "")]
    public void Describe_explains_where_a_network_came_from(string name, string? project, string? adapter, string expected)
        => Assert.Equal(expected, NetworkCatalog.Describe(name, project, adapter));

    [Fact]
    public void A_compose_network_is_described_by_its_project_even_if_it_has_a_default_name()
        => Assert.Equal("Created by Compose: shop", NetworkCatalog.Describe("bridge", "shop", null));

    [Theory]
    [InlineData("nat", "NAT")]
    [InlineData("transparent", "Transparent")]
    [InlineData("l2bridge", "L2 bridge")]
    [InlineData("overlay", "Overlay")]
    [InlineData("l2tunnel", "L2 tunnel")]
    [InlineData("custom-driver", "custom-driver")]
    public void Network_mode_is_shown_in_plain_words(string driver, string expected)
        => Assert.Equal(expected, new NetworkItem("id", "n", driver, "", "", 0, "").ModeText);

    [Fact]
    public void Network_flags_and_blank_addresses()
    {
        var nat = new NetworkItem("id", "nat", "NAT", "172.28.80.0/20", "172.28.80.1", 3, "Default network");
        var bare = new NetworkItem("id", "x", "l2bridge", "", "", 0, "");

        Assert.True(nat.IsNat);
        Assert.False(nat.IsTransparent);
        Assert.True(bare.IsL2Bridge);
        Assert.Equal("n/a", bare.SubnetText);
        Assert.Equal("n/a", bare.GatewayText);
        Assert.Equal("172.28.80.0/20", nat.SubnetText);
    }
}
