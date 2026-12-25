using System.Globalization;

namespace BoardHub.Core.Internal;

internal static class Parsing
{
    /// <summary>
    /// Checks the address of an instance, which can live below a path of its host, and makes it end with a slash, so that
    /// others can be resolved against it.
    /// </summary>
    public static Uri BaseAddress(Uri address, string parameterName) =>
        address.IsAbsoluteUri && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
            ? new Uri(address.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/")
            : throw new ArgumentException($"'{address}' is not an absolute HTTP address.", parameterName);

    /// <summary>Splits a two-part workspace path, rejecting parts that would change the meaning of a request URL.</summary>
    public static (string First, string Second) WorkspacePath(string path, string format)
    {
        var parts = WorkspacePath(path, [format]);
        return (parts[0], parts[1]);
    }

    /// <summary>Splits a workspace path that has as many parts as one of the formats.</summary>
    public static string[] WorkspacePath(string path, string[] formats) =>
        WorkspacePath(path, formats, length => formats.Any(format => format.Split('/').Length == length));

    /// <summary>Checks a workspace path with any number of groups in front of the last part.</summary>
    public static string NestedWorkspacePath(string path, string[] formats) =>
        string.Join("/", WorkspacePath(path, formats, length => length >= 2));

    private static string[] WorkspacePath(string path, string[] formats, Func<int, bool> isValidLength)
    {
        var parts = (path ?? throw new ArgumentNullException(nameof(path))).Split('/');
        return isValidLength(parts.Length) && !parts.Any(part => string.IsNullOrWhiteSpace(part) || part is "." or "..")
            ? parts
            : throw new ArgumentException(
                $"'{path}' is not a valid workspace path; expected '{string.Join("' or '", formats)}'.", nameof(path));
    }

    public static int ItemNumber(string id)
    {
        if (id is null)
            throw new ArgumentNullException(nameof(id));

        return int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number
            : throw new ArgumentException($"'{id}' is not a valid id; expected a positive number.", nameof(id));
    }

    /// <summary>Checks and normalizes a commit hash. Which lengths are valid depends on the vendor.</summary>
    public static string CommitHash(string hash, int minLength, int maxLength)
    {
        if (hash is null)
            throw new ArgumentNullException(nameof(hash));

        if (hash.Length >= minLength && hash.Length <= maxLength && hash.All(Uri.IsHexDigit))
            return hash.ToLowerInvariant();

        var length = minLength == maxLength ? $"{minLength}" : $"{minLength} to {maxLength}";
        throw new ArgumentException($"'{hash}' is not a valid commit hash; expected {length} hexadecimal characters.", nameof(hash));
    }

    public static string BranchName(string branch)
    {
        if (branch is null)
            throw new ArgumentNullException(nameof(branch));

        return string.IsNullOrWhiteSpace(branch) ? throw new ArgumentException("The name of the branch is empty.", nameof(branch)) : branch;
    }

    /// <summary>Splits a text to search for into words, without the characters that vendors use for quoting and wildcards.</summary>
    public static IReadOnlyList<string> SearchWords(string text)
    {
        if (text is null)
            throw new ArgumentNullException(nameof(text));

        // Vendors don't index punctuation, so a word of nothing else would never be found.
        var words = text
            .Split([' ', '\t', '\r', '\n', '"', '\\', '*'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Any(char.IsLetterOrDigit))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return words.Count > 0 ? words : throw new ArgumentException("The text contains no words to search for.", nameof(text));
    }

    public static WorkItemKind Kind(string typeName) => typeName.ToLowerInvariant() switch
    {
        "issue" => WorkItemKind.Issue,
        "epic" => WorkItemKind.Epic,
        "feature" => WorkItemKind.Feature,
        "story" or "user story" or "product backlog item" or "requirement" => WorkItemKind.Story,
        "task" => WorkItemKind.Task,
        "bug" => WorkItemKind.Bug,
        _ => WorkItemKind.Other,
    };
}
