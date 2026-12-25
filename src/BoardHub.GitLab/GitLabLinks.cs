using System.Globalization;
using System.Text.RegularExpressions;

namespace BoardHub.GitLab;

/// <summary>Finds the issues that the message of a commit closes, which GitLab does not expose.</summary>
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
