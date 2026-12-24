using System.Globalization;
using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.GitHub;

internal sealed class GitHubWorkItem(WebApiClient api, IssueDto issue) : IWorkItem
{
    private const string RepositoryUrlPrefix = "https://api.github.com/repos/";

    public string Id { get; } = issue.Number.ToString(CultureInfo.InvariantCulture);

    // Parents and children can live in another repository, so this can't come from the workspace.
    public string WorkspacePath { get; } = issue.RepositoryUrl.Substring(RepositoryUrlPrefix.Length);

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

    public IReadOnlyList<string> Assignees { get; } = [.. issue.Assignees.Select(user => user.Login)];

    private string ApiPath => $"repos/{WorkspacePath}/issues/{Id}";

    public async Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default)
    {
        var parent = await api.FindAsync<IssueDto>($"{ApiPath}/parent", cancellationToken).ConfigureAwait(false);
        return parent is null ? null : new GitHubWorkItem(api, parent);
    }

    public async Task<IReadOnlyList<IWorkItem>> GetChildrenAsync(CancellationToken cancellationToken = default)
    {
        var children = await api.GetAllPagesAsync<IssueDto>(
            $"{ApiPath}/sub_issues?per_page=100", cancellationToken).ConfigureAwait(false);
        return [.. children.Select(child => new GitHubWorkItem(api, child))];
    }

    public async Task<IReadOnlyList<IWorkItem>> GetRelatedWorkItemsAsync(CancellationToken cancellationToken = default)
    {
        var related = await Task.WhenAll(
            api.GetAllPagesAsync<IssueDto>($"{ApiPath}/dependencies/blocked_by?per_page=100", cancellationToken),
            api.GetAllPagesAsync<IssueDto>($"{ApiPath}/dependencies/blocking?per_page=100", cancellationToken)).ConfigureAwait(false);
        return [.. related.SelectMany(issues => issues).Select(other => new GitHubWorkItem(api, other))];
    }

    public async Task<IReadOnlyList<IPullRequest>> GetPullRequestsAsync(CancellationToken cancellationToken = default)
    {
        var links = await GitHubLinks.GetClosingPullRequestsAsync(api, WorkspacePath, issue.Number, cancellationToken).ConfigureAwait(false);
        var pulls = await Task.WhenAll(links.Select(link => api.FindAsync<PullRequestDto>(
            $"repos/{link.Repository.NameWithOwner}/pulls/{link.Number}", cancellationToken))).ConfigureAwait(false);
        return
        [
            .. pulls
                .OfType<PullRequestDto>()
                .OrderByDescending(pull => pull.CreatedAt)
                // Only the source of a pull request can be without a repository.
                .Select(pull => new GitHubPullRequest(api, pull.Base.Repo!, pull)),
        ];
    }

    public async Task<IReadOnlyList<IDiscussion>> GetDiscussionsAsync(CancellationToken cancellationToken = default)
    {
        var comments = await api.GetAllPagesAsync<CommentDto>(
            $"{ApiPath}/comments?per_page=100", cancellationToken).ConfigureAwait(false);
        return [.. comments.Select(GitHubMapping.Discussion)];
    }
}
