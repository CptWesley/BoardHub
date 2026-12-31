using BoardHub.Core;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BoardHub.GitLab;

/// <summary>Finds what texts refer to, as far as GitLab does not expose that.</summary>
internal static class GitLabLinks
{
    /// <summary>"#1", "GL-1", "project#1" in the same group, "group/project#1" or the address of an issue or work item.</summary>
    private const string Reference =
        @"(?:(?<url>https?://[^\s#?]+?/-/(?:issues|work_items)/)|(?<path>[\w.-]+(?:/[\w.-]+)*)?#|GL-)(?<number>[0-9]{1,9})\b";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The default pattern of GitLab, which instances can change. One keyword can be followed by several issues: "Closes #1,
    /// #2 and group/project#3".
    /// </summary>
    private static readonly Regex ClosingClause = new(
        $@"\b(?:[Cc]los(?:e[sd]?|ing)|[Ff]ix(?:e[sd]|ing)?|[Rr]esolv(?:e[sd]?|ing)|[Ii]mplement(?:s|ed|ing)?):? +(?:(?:issues? +)?{Reference}(?: *,? +and +| *,? *))+",
        RegexOptions.CultureInvariant,
        Timeout);

    /// <summary>
    /// Any reference to an issue ("#1" or "GL-1"), epic ("&amp;1") or merge request ("!1"), optionally preceded by the path of its
    /// project or group, or the address of one.
    /// </summary>
    private static readonly Regex AnyReference = new(
        @"(?<![\w/&#!.-])(?:(?<url>https?://[^\s#?()]+?/-/(?:issues|work_items|epics|(?<pull>merge_requests))/)|(?<!\]\()(?<path>[\w.-]+(?:/[\w.-]+)*)?(?:#|(?<epic>&)|(?<pull>!))|GL-)(?<number>[0-9]{1,9})\b",
        RegexOptions.CultureInvariant,
        Timeout);

    private static readonly Regex SingleReference = new(Reference, RegexOptions.CultureInvariant, Timeout);

    /// <summary>Finds the references that close an issue. Those to other instances are left out.</summary>
    /// <param name="message">The message of the commit.</param>
    /// <param name="workspacePath">The path of the project with the commit.</param>
    /// <param name="root">The normalized address of the instance.</param>
    public static IReadOnlyList<(string WorkspacePath, int Number)> FindClosingReferences(string message, string workspacePath, Uri root) =>
    [
        .. ClosingClause.Matches(message)
            .Cast<Match>()
            .SelectMany(clause => SingleReference.Matches(clause.Value).Cast<Match>())
            .Select(reference => (
                WorkspacePath: GetWorkspacePath(reference, workspacePath, root),
                Number: int.Parse(reference.Groups["number"].Value, CultureInfo.InvariantCulture)))
            .Where(reference => reference.WorkspacePath is not null)
            .Select(reference => (reference.WorkspacePath!, reference.Number))
            .Distinct(),
    ];

    /// <summary>Finds all references. Those to other instances are left out.</summary>
    /// <param name="text">The text to search, in which code must have been removed when it is Markdown.</param>
    /// <param name="workspacePath">The path of the project or group with the text.</param>
    /// <param name="isGroup">Whether that is a group.</param>
    /// <param name="root">The normalized address of the instance.</param>
    public static IEnumerable<(string WorkspacePath, string Id, bool IsPullRequest)> FindReferences(
        string text, string workspacePath, bool isGroup, Uri root)
    {
        // Short references are relative to the group, so a group itself needs something in place of the project.
        var project = isGroup ? $"{workspacePath}/" : workspacePath;
        foreach (var reference in AnyReference.Matches(text).Cast<Match>())
        {
            var path = reference.Groups["epic"].Success
                ? GetGroupPath(reference, project)
                : GetWorkspacePath(reference, project, root)?.TrimEnd('/');
            if (path is { Length: > 0 })
                yield return (path, reference.Groups["number"].Value.TrimStart('0'), reference.Groups["pull"].Success);
        }
    }

    /// <summary>
    /// Finds what the notes tell in which GitLab records changes. These are the only source of most links, and always English.
    /// </summary>
    public static WorkItemRelationships GetRelationship(string systemNote)
    {
        return systemNote switch
        {
            _ when systemNote.StartsWith("mentioned in ", StringComparison.Ordinal) => WorkItemRelationships.Mentioning,
            _ when systemNote.Contains(" as a duplicate of this ") => WorkItemRelationships.Duplicate,
            _ when systemNote.Contains(" as a duplicate of ") => WorkItemRelationships.Original,
            _ when Is("moved from ") || Is("promoted from ") => WorkItemRelationships.MoveSource,
            _ when Is("moved to ") || Is("promoted to ") => WorkItemRelationships.MoveTarget,
            _ when Is("cloned from ") => WorkItemRelationships.CloneSource,
            _ when Is("cloned to ") => WorkItemRelationships.CloneTarget,
            _ => WorkItemRelationships.None,
        };

        bool Is(string start) => systemNote.StartsWith(start, StringComparison.Ordinal);
    }

    private static string GetGroupPath(Match reference, string projectPath) =>
        reference.Groups["path"] is { Success: true } path ? path.Value : projectPath.Substring(0, projectPath.LastIndexOf('/'));

    private static string? GetWorkspacePath(Match reference, string workspacePath, Uri root)
    {
        if (reference.Groups["url"] is { Success: true } url)
        {
            return Uri.TryCreate(url.Value, UriKind.Absolute, out var address) && root.IsBaseOf(address)
                ? GitLabAddress.GetWorkspacePath(address, root)
                : null;
        }

        if (reference.Groups["path"] is not { Success: true } path)
            return workspacePath;

        return path.Value.Contains("/")
            ? path.Value
            : workspacePath.Substring(0, workspacePath.LastIndexOf('/') + 1) + path.Value;
    }
}
