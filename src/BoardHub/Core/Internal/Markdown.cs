using System.Text.RegularExpressions;

namespace BoardHub.Core.Internal;

internal static class Markdown
{
    /// <summary>Code, whether in a block or in the middle of a line.</summary>
    private static readonly Regex Code = new(
        @"(?<!`)(`+)(?!`).+?(?<!`)\1(?!`)", RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Replaces code by a backtick, as vendors don't recognize references in it.</summary>
    public static string RemoveCode(string? text) => Code.Replace(text ?? string.Empty, "`");
}
