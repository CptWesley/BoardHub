using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.GitHub;

internal sealed class GitHubWorkItem(WebApiClient api, IssueDto issue) : IWorkItem
{
    private const string RepositoryUrlSeparator = "/repos/";

    /// <summary>
    /// Whether the REST API has the parent and children of an issue. Only that of github.com does, where it is the better
    /// choice: unlike GraphQL, it allows anonymous access.
    /// </summary>
    private readonly bool _hasRestHierarchy = issue.RepositoryUrl.StartsWith("https://api.github.com/", StringComparison.Ordinal);

    public string Id { get; } = issue.Number.ToString(CultureInfo.InvariantCulture);

    // Parents and children can live in another repository, so this can't come from the workspace. The address is
    // "https://api.github.com/repos/owner/repository", or "https://host/api/v3/repos/owner/repository" on a server.
    public string WorkspacePath { get; } = issue.RepositoryUrl.Substring(
        issue.RepositoryUrl.IndexOf(RepositoryUrlSeparator, StringComparison.Ordinal) + RepositoryUrlSeparator.Length);

    public string Title => issue.Title;

    public string? Description => issue.Body;

    public string Author => GitHubMapping.Author(issue.User);

    public IReadOnlyList<string> Labels { get; } = [.. issue.Labels.Select(label => label.Name)];

    public DateTime CreatedAt => issue.CreatedAt;

    public DateTime UpdatedAt => issue.UpdatedAt;

    public DateTime? ClosedAt => issue.ClosedAt;

    public Uri Url { get; } = new(issue.HtmlUrl);

    public WorkItemKind Kind => issue.Type is null ? WorkItemKind.Issue : Parsing.Kind(issue.Type.Name);

    public string? KindName => issue.Type?.Name;

    public WorkItemState State => issue.State == "closed" ? WorkItemState.Closed : WorkItemState.Open;

    public string StateName => issue.State;

    public string? StateReason => issue.StateReason;

    public string? Priority => null;

    public string? Iteration => issue.Milestone?.Title;

    public IReadOnlyList<string> Areas => [];

    public IReadOnlyList<string> Assignees { get; } = [.. issue.Assignees.Select(user => user.Login)];

    private string ApiPath => $"repos/{WorkspacePath}/issues/{Id}";

    public async Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default)
    {
        var path = $"{ApiPath}/parent";
        if (!_hasRestHierarchy)
        {
            var links = await GitHubLinks.GetParentAsync(api, WorkspacePath, issue.Number, cancellationToken).ConfigureAwait(false);
            if (links.Count == 0)
                return null;

            path = IssuePath(links[0]);
        }

        var parent = await api.FindAsync<IssueDto>(path, cancellationToken).ConfigureAwait(false);
        return parent is null ? null : new GitHubWorkItem(api, parent);
    }

    public async IAsyncEnumerable<IWorkItem> GetChildrenAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!_hasRestHierarchy)
        {
            var links = await GitHubLinks.GetSubIssuesAsync(api, WorkspacePath, issue.Number, cancellationToken).ConfigureAwait(false);
            var issues = await Task.WhenAll(
                links.Select(link => api.FindAsync<IssueDto>(IssuePath(link), cancellationToken))).ConfigureAwait(false);
            foreach (var child in issues.OfType<IssueDto>())
                yield return new GitHubWorkItem(api, child);
            yield break;
        }

        var children = api.GetPagedAsync<IssueDto>($"{ApiPath}/sub_issues?per_page=100", cancellationToken);
        await foreach (var child in children.ConfigureAwait(false))
            yield return new GitHubWorkItem(api, child);
    }

    public async IAsyncEnumerable<IWorkItem> GetRelatedWorkItemsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Both lists are usually a single page, so requesting them at the same time beats streaming them one after the other.
        var related = await Task.WhenAll(
            api.GetAllPagesAsync<IssueDto>($"{ApiPath}/dependencies/blocked_by?per_page=100", cancellationToken),
            api.GetAllPagesAsync<IssueDto>($"{ApiPath}/dependencies/blocking?per_page=100", cancellationToken)).ConfigureAwait(false);
        foreach (var other in related.SelectMany(issues => issues))
            yield return new GitHubWorkItem(api, other);
    }

    public async IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = await GitHubLinks.GetClosingPullRequestsAsync(api, WorkspacePath, issue.Number, cancellationToken).ConfigureAwait(false);
        var pulls = await Task.WhenAll(links.Select(link => api.FindAsync<PullRequestDto>(
            $"repos/{link.Repository.NameWithOwner}/pulls/{link.Number}", cancellationToken))).ConfigureAwait(false);
        foreach (var pull in pulls.OfType<PullRequestDto>().OrderByDescending(pull => pull.CreatedAt))
        {
            // Only the source of a pull request can be without a repository.
            yield return new GitHubPullRequest(api, pull.Base.Repo!, pull);
        }
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var comments = api.GetPagedAsync<CommentDto>($"{ApiPath}/comments?per_page=100", cancellationToken);
        await foreach (var comment in comments.ConfigureAwait(false))
            yield return GitHubMapping.Discussion(comment);
    }

    private static string IssuePath(LinkDto link) => $"repos/{link.Repository.NameWithOwner}/issues/{link.Number}";
}
