namespace DockerWinServer.Tests;

public sealed class AnsiTextTests
{
    [Theory]
    [InlineData("\u001b[31mred\u001b[0m text", "red text")]
    [InlineData("\u001b[2J\u001b[Hcleared", "cleared")]
    [InlineData("\u001b]0;window title\u0007prompt>", "prompt>")]
    [InlineData("line1\r\nline2\r\n", "line1\nline2\n")]
    [InlineData("progress 50%\rprogress 100%", "progress 50%progress 100%")]
    [InlineData("plain text", "plain text")]
    public void Colour_and_cursor_codes_are_removed(string input, string expected)
        => Assert.Equal(expected, AnsiText.Strip(input));
}
