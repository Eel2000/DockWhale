namespace DockerWinServer.Tests;

public sealed class BuildArgsParserTests
{
    [Fact]
    public void Arguments_are_read_one_per_line_and_may_contain_equals_signs_in_the_value()
    {
        var (args, errors) = BuildArgsParser.Parse("VERSION=1.2.3\r\nCONN=Server=sql;Db=shop\n\n EMPTY= ");

        Assert.Empty(errors);
        Assert.Equal("1.2.3", args["VERSION"]);
        Assert.Equal("Server=sql;Db=shop", args["CONN"]);
        Assert.Equal("", args["EMPTY"].Trim());
    }

    [Fact]
    public void A_later_line_replaces_an_earlier_one_with_the_same_name()
    {
        var (args, _) = BuildArgsParser.Parse("A=1\nA=2");
        Assert.Equal("2", Assert.Single(args).Value);
    }

    [Fact]
    public void Lines_that_are_not_arguments_are_reported_by_name()
    {
        var (args, errors) = BuildArgsParser.Parse("fine=1\nnot an arg\n=novalue");

        Assert.Single(args);
        Assert.Equal(2, errors.Count);
        Assert.Contains("not an arg", errors[0]);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("build", true)]
    [InlineData("runtime-stage_2", true)]
    [InlineData("two words", false)]
    [InlineData("-bad", false)]
    public void Stage_names_follow_the_dockerfile_rules(string name, bool valid)
        => Assert.Equal(valid, BuildArgsParser.IsValidStage(name));
}
