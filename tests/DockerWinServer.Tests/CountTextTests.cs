namespace DockerWinServer.Tests;

public sealed class CountTextTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(950, "950")]
    [InlineData(1_000, "1K")]
    [InlineData(12_345, "12.3K")]
    [InlineData(223_345, "223K")]
    [InlineData(4_200_000, "4.2M")]
    [InlineData(3_933_520_518, "3.9B")]
    public void Counts_are_shortened(long count, string expected)
        => Assert.Equal(expected, CountText.Short(count).Replace(',', '.'));
}
