namespace DockerWinServer.Tests;

public sealed class RunSpecParserTests
{
    private static (RunSpec? Spec, IReadOnlyList<string> Errors) Parse(
        string image = "nginx", string name = "", string ports = "", string volumes = "", string env = "",
        RestartMode restart = RestartMode.No, IsolationMode isolation = IsolationMode.Default, string network = "")
        => RunSpecParser.Parse(image, name, ports, volumes, env, restart, isolation, network);

    [Theory]
    [InlineData("8080:80", "8080", "80", "tcp")]
    [InlineData("80", "", "80", "tcp")]
    [InlineData("53:53/udp", "53", "53", "udp")]
    [InlineData("443:443/TCP", "443", "443", "tcp")]
    public void Ports_are_read_in_every_supported_form(string text, string host, string container, string protocol)
    {
        var p = RunSpecParser.ParsePort(text);
        Assert.NotNull(p);
        Assert.Equal((host, container, protocol), (p.HostPort, p.ContainerPort, p.Protocol));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("70000:80")]
    [InlineData("80:80:80")]
    [InlineData("80/ftp")]
    public void Things_that_are_not_ports_are_rejected(string text) => Assert.Null(RunSpecParser.ParsePort(text));

    [Theory]
    [InlineData(@"C:\data:C:\app\data", @"C:\data", @"C:\app\data", false)]
    [InlineData(@"C:\data:C:\app\data:ro", @"C:\data", @"C:\app\data", true)]
    [InlineData(@"mydata:C:\app\data", "mydata", @"C:\app\data", false)]
    [InlineData(@"\\server\share:C:\mnt:RW", @"\\server\share", @"C:\mnt", false)]
    public void Folders_and_volumes_are_read_with_their_access(string text, string source, string target, bool readOnly)
    {
        var v = RunSpecParser.ParseVolume(text);
        Assert.NotNull(v);
        Assert.Equal((source, target, readOnly), (v.Source, v.Target, v.ReadOnly));
    }

    [Theory]
    [InlineData("C:\\data")]
    [InlineData("data:/app")]
    [InlineData(@"C:\a:relative")]
    public void Volumes_without_a_target_inside_the_container_are_rejected(string text) => Assert.Null(RunSpecParser.ParseVolume(text));

    [Fact]
    public void A_bind_is_written_the_way_the_engine_expects()
    {
        Assert.Equal(@"C:\a:C:\b", new VolumeMapping(@"C:\a", @"C:\b", false).Bind);
        Assert.Equal(@"C:\a:C:\b:ro", new VolumeMapping(@"C:\a", @"C:\b", true).Bind);
    }

    [Fact]
    public void A_complete_form_becomes_a_spec()
    {
        var (spec, errors) = Parse("Nginx:1.27", "web-1", "8080:80\r\n8443:443", @"C:\site:C:\inetpub:ro", "A=1\nB=two words", RestartMode.Always, IsolationMode.HyperV, "nat");

        Assert.Empty(errors);
        Assert.NotNull(spec);
        Assert.Equal("nginx:1.27", spec.Image);
        Assert.Equal("web-1", spec.Name);
        Assert.Equal(2, spec.Ports.Count);
        Assert.Single(spec.Volumes);
        Assert.Equal(["A=1", "B=two words"], spec.Env);
        Assert.Equal(RestartMode.Always, spec.Restart);
        Assert.Equal(IsolationMode.HyperV, spec.Isolation);
        Assert.Equal("nat", spec.Network);
    }

    [Fact]
    public void Every_problem_is_reported_at_once_and_no_spec_is_made()
    {
        var (spec, errors) = Parse("bad image", "-x", "abc", "nope", "novar");

        Assert.Null(spec);
        Assert.Equal(5, errors.Count);
    }

    [Fact]
    public void The_same_host_port_twice_is_an_error_but_engine_chosen_ports_may_repeat()
    {
        Assert.NotEmpty(Parse(ports: "8080:80\n8080:81").Errors);
        Assert.Empty(Parse(ports: "80\n81").Errors);
    }

    [Fact]
    public void An_empty_name_is_allowed_and_a_bad_one_is_not()
    {
        Assert.Empty(Parse(name: "").Errors);
        Assert.NotEmpty(Parse(name: "has space").Errors);
    }

    [Theory]
    [InlineData("Error response from daemon: No such image: foo:latest", "pull")]
    [InlineData("Conflict. The container name \"/web\" is already in use by container", "already exists")]
    [InlineData("Bind for 0.0.0.0:80 failed: port is already allocated", "port")]
    [InlineData("hcsshim: the isolation mode is not supported", "isolation")]
    public void Engine_errors_are_explained_in_plain_words(string raw, string expectedWord)
        => Assert.Contains(expectedWord, RunErrors.Describe(raw), StringComparison.OrdinalIgnoreCase);
}
