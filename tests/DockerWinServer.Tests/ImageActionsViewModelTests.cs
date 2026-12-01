namespace DockerWinServer.Tests;

public sealed class ImageActionsViewModelTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"dws-reg-{Guid.NewGuid():N}.dat");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"dws-img-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static ImageItem Image(string repository = "myorg/app", string tag = "1.0") =>
        new("sha256:" + new string('a', 64), repository, tag, 1000, DateTime.UtcNow);

    private ImageActionsViewModel Create(ImageItem? selected, RegistryStore? store = null) =>
        new(new DockerService(), store ?? new RegistryStore(_file), () => selected, () => Task.CompletedTask);

    [Fact]
    public void The_forms_open_one_at_a_time()
    {
        var vm = Create(Image());

        vm.OpenTagCommand.Execute(null);
        Assert.True(vm.IsTagOpen);

        vm.OpenBuildCommand.Execute(null);
        Assert.True(vm.IsBuildOpen);
        Assert.False(vm.IsTagOpen);

        vm.ClosePanelCommand.Execute(null);
        Assert.False(vm.HasPanel);
    }

    [Fact]
    public void Nothing_opens_the_tag_form_without_a_selected_image()
    {
        var vm = Create(null);
        vm.OpenTagCommand.Execute(null);
        Assert.False(vm.IsTagOpen);
    }

    [Fact]
    public async Task A_new_name_must_be_a_valid_image_name()
    {
        var vm = Create(Image());
        vm.OpenTagCommand.Execute(null);
        vm.NewName = "not valid";

        await vm.ApplyTagCommand.ExecuteAsync(null);

        Assert.True(vm.StatusShowsBad);
        Assert.True(vm.IsTagOpen);
    }

    [Fact]
    public async Task Push_asks_for_a_sign_in_first_and_names_the_registry()
    {
        var vm = Create(Image("ghcr.io/eel/app"));

        await vm.PushCommand.ExecuteAsync(null);

        Assert.True(vm.StatusShowsBad);
        Assert.Contains("ghcr.io", vm.StatusText);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Push_with_a_saved_sign_in_goes_on_and_fails_cleanly_without_an_engine()
    {
        var store = new RegistryStore(_file);
        store.Upsert(new RegistryLogin("docker.io", "u", "p"));
        var vm = Create(Image(), store);

        await vm.PushCommand.ExecuteAsync(null);   // no engine connected in tests

        Assert.True(vm.StatusShowsBad);
        Assert.DoesNotContain("sign in", vm.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Build_needs_a_folder_with_a_dockerfile_and_a_valid_name()
    {
        Directory.CreateDirectory(_folder);
        var vm = Create(null);
        vm.OpenBuildCommand.Execute(null);
        vm.BuildFolder = _folder;
        vm.BuildName = "myapp:1.0";

        await vm.StartBuildCommand.ExecuteAsync(null);
        Assert.True(vm.StatusShowsBad);          // no Dockerfile yet

        File.WriteAllText(Path.Combine(_folder, "Dockerfile"), "FROM scratch");
        vm.BuildName = "bad name";
        await vm.StartBuildCommand.ExecuteAsync(null);
        Assert.True(vm.StatusShowsBad);          // Dockerfile found, name rejected
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void Build_cannot_start_until_a_folder_and_a_name_are_given()
    {
        var vm = Create(null);
        Assert.False(vm.StartBuildCommand.CanExecute(null));

        vm.BuildFolder = _folder;
        vm.BuildName = "myapp";

        Assert.True(vm.StartBuildCommand.CanExecute(null));
    }

    [Fact]
    public void Remove_unused_asks_first()
    {
        var vm = Create(null);
        vm.AskPruneCommand.Execute(null);
        Assert.True(vm.IsPruneOpen);
    }

    [Fact]
    public async Task Build_arguments_and_the_stage_are_checked_before_anything_is_sent()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "Dockerfile"), "FROM scratch");
        var vm = Create(null);
        vm.OpenBuildCommand.Execute(null);
        vm.BuildFolder = _folder;
        vm.BuildName = "app:1";

        vm.BuildArgs = "not an argument";
        await vm.StartBuildCommand.ExecuteAsync(null);
        Assert.True(vm.StatusShowsBad);
        Assert.Contains("not an argument", vm.StatusText);

        vm.BuildArgs = "A=1";
        vm.BuildTarget = "bad stage";
        await vm.StartBuildCommand.ExecuteAsync(null);
        Assert.True(vm.StatusShowsBad);
        Assert.DoesNotContain("not an argument", vm.StatusText);
        Assert.False(vm.IsBusy);
    }
}
