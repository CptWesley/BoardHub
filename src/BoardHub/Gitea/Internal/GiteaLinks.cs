using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace BoardHub.Gitea.Internal;

/// <summary>Finds what texts refer to, which Gitea only exposes from the side of what is referred to.</summary>
internal static class GiteaLinks
{
    private const string Path = @"(?<path>(?!\.\.?/)[a-z0-9_.-]+/(?!\.\.?[#!/])[a-z0-9_.-]+)";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The default keywords, which instances can change, with the references they apply to: "Fixes #1", "closes: owner/repository#1"
    /// or the address of an issue. Every issue needs its own keyword, and is only mentioned without one. References to pull
    /// requests are included, as these can only be told apart by requesting them.
    /// </summary>
    private static readonly Regex Reference = new(
        $@"(?<![^\s(\[])(?:(?:(?<closes>close[sd]?|fix(?:e[sd])?|resolve[sd]?)|(?<reopens>reopen(?:s|ed)?)):? )?(?:{Path}?[#!]|(?<root>https?://[^\s#?]+?/){Path}/(?:issues|pulls)/)(?<number>[0-9]{{1,9}})(?=[\s)\]'""]|[:;,.?!](?:\s|$)|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        Timeout);

    /// <summary>Finds the references that close an issue. Those to other instances are left out.</summary>
    /// <param name="text">The text to search, such as the message of a commit.</param>
    /// <param name="repository">The repository with the text.</param>
    public static IEnumerable<(string WorkspacePath, int Number)> FindClosingReferences(string text, RepositoryDto repository) =>
        FindReferences(text, repository.FullName, repository.HtmlUrl)
            .Where(reference => (reference.Relationships & PullRequestRelationships.Closes) != 0)
            .Select(reference => (reference.WorkspacePath, reference.Number));

    /// <summary>Finds all references, with what they would do when the text is that of a pull request.</summary>
    /// <param name="text">The text to search.</param>
    /// <param name="workspacePath">The path of the repository with the text.</param>
    /// <param name="address">The address of the repository or anything in it, to recognize references to the same instance.</param>
    public static IEnumerable<(string WorkspacePath, int Number, PullRequestRelationships Relationships)> FindReferences(
        string text, string workspacePath, string address)
    {
        // The address of a repository is that of the instance, followed by its path.
        var root = address.Substring(0, Math.Max(0, $"{address}/".LastIndexOf($"{workspacePath}/", StringComparison.OrdinalIgnoreCase)));
        return Reference.Matches(text)
            .Cast<Match>()
            .Where(match => !match.Groups["root"].Success || match.Groups["root"].Value.Equals(root, StringComparison.OrdinalIgnoreCase))
            .Select(match => (
                match.Groups["path"] is { Success: true } path ? path.Value : workspacePath,
                int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture),
                PullRequestRelationships.Mentions
                    | (match.Groups["closes"].Success ? PullRequestRelationships.Closes : PullRequestRelationships.None)
                    | (match.Groups["reopens"].Success ? PullRequestRelationships.Reopens : PullRequestRelationships.None)));
    }

    /// <summary>Like <see cref="FindReferences"/>, for Markdown, in which references in code don't count.</summary>
    public static IEnumerable<(string WorkspacePath, int Number, PullRequestRelationships Relationships)> FindReferencesInMarkdown(
        string? text, string workspacePath, string address) =>
        FindReferences(Markdown.RemoveCode(text), workspacePath, address);

    /// <summary>
    /// Gets what an issue or pull request depends on ("dependencies") or what depends on it ("blocks"), which can be both issues
    /// and pull requests.
    /// </summary>
    public static async Task<IEnumerable<IssueDto>> GetDependenciesAsync(
        WebApiClient api, string workspacePath, string id, string direction, CancellationToken cancellationToken)
    {
        try
        {
            var issues = await api.GetAllNumberedPagesAsync<IssueDto>(
                $"repos/{workspacePath}/issues/{id}/{direction}", cancellationToken).ConfigureAwait(false);

            // What can't be read is replaced by a placeholder without a repository.
            return issues.Where(issue => issue.Repository is not null);
        }
        catch (PlatformException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // Repositories can turn dependencies off.
            return [];
        }
    }

    public static Task<List<TimelineEventDto>> GetTimelineAsync(
        WebApiClient api, string workspacePath, string id, CancellationToken cancellationToken) =>
        api.GetAllNumberedPagesAsync<TimelineEventDto>($"repos/{workspacePath}/issues/{id}/timeline", cancellationToken);

    /// <summary>Gets an issue, or null when it can't be read or is a pull request.</summary>
    public static async Task<IWorkItem?> FindWorkItemAsync(
        WebApiClient api, string workspacePath, string id, CancellationToken cancellationToken)
    {
        var issue = await api.FindAsync<IssueDto>($"repos/{workspacePath}/issues/{id}", cancellationToken).ConfigureAwait(false);
        return issue is { PullRequest: null } ? new GiteaWorkItem(api, issue) : null;
    }

    /// <summary>Gets a pull request, or null when it can't be read or is an issue.</summary>
    public static async Task<IPullRequest?> FindPullRequestAsync(
        WebApiClient api, string workspacePath, string id, CancellationToken cancellationToken)
    {
        // Only the source of a pull request can be without a repository.
        var pull = await api.FindAsync<PullRequestDto>($"repos/{workspacePath}/pulls/{id}", cancellationToken).ConfigureAwait(false);
        return pull is null ? null : new GiteaPullRequest(api, pull.Base.Repo!, pull);
    }

    /// <summary>Gets the issues behind references, leaving out pull requests and what can't be read.</summary>
    public static async Task<IEnumerable<IssueDto>> GetIssuesAsync(
        WebApiClient api, IEnumerable<(string WorkspacePath, int Number)> references, CancellationToken cancellationToken)
    {
        var issues = await Task.WhenAll(references.Distinct().Select(reference => api.FindAsync<IssueDto>(
            $"repos/{reference.WorkspacePath}/issues/{reference.Number}", cancellationToken))).ConfigureAwait(false);
        return issues.OfType<IssueDto>().Where(issue => issue.PullRequest is null);
    }
}
