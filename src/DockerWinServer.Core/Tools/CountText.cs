using System.Globalization;

namespace DockerWinServer.Core.Tools;

/// <summary>Short counts for download numbers: 950, 12K, 4.2M, 3.9B.</summary>
public static class CountText
{
    public static string Short(long count)
    {
        static string Scaled(double value, string suffix) =>
            (value >= 100 ? Math.Round(value).ToString("0", CultureInfo.CurrentCulture) : value.ToString("0.#", CultureInfo.CurrentCulture)) + suffix;

        return count switch
        {
            >= 1_000_000_000 => Scaled(count / 1_000_000_000d, "B"),
            >= 1_000_000 => Scaled(count / 1_000_000d, "M"),
            >= 1_000 => Scaled(count / 1_000d, "K"),
            _ => count.ToString(CultureInfo.CurrentCulture),
        };
    }
}
