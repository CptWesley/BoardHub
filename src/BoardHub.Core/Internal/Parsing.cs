using System.Globalization;

namespace BoardHub.Core.Internal;

internal static class Parsing
{
    /// <summary>Splits a two-part workspace path, rejecting parts that would change the meaning of a request URL.</summary>
    public static (string First, string Second) WorkspacePath(string path, string format)
    {
        var parts = WorkspacePath(path, [format]);
        return (parts[0], parts[1]);
    }

    /// <summary>Splits a workspace path that has as many parts as one of the formats.</summary>
    public static string[] WorkspacePath(string path, string[] formats)
    {
        var parts = (path ?? throw new ArgumentNullException(nameof(path))).Split('/');
        if (formats.All(format => format.Split('/').Length != parts.Length)
            || parts.Any(part => string.IsNullOrWhiteSpace(part) || part is "." or ".."))
        {
            throw new ArgumentException(
                $"'{path}' is not a valid workspace path; expected '{string.Join("' or '", formats)}'.", nameof(path));
        }

        return parts;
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
