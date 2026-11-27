using System.Globalization;

namespace DockerWinServer.Core.Resources;

public static class StringExtensions
{
    /// <summary>
    /// Fills a resource template, e.g. <c>Strings.Status_Connected.Fmt(version)</c>.
    /// Always use this with a complete sentence from <see cref="Strings"/>; never build UI text by concatenation.
    /// </summary>
    public static string Fmt(this string template, params object?[] args)
        => string.Format(CultureInfo.CurrentCulture, template, args);
}
