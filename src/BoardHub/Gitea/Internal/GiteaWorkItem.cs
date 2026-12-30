using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.Gitea.Internal;

internal sealed class GiteaWorkItem(WebApiClient api, IssueDto issue) : IWorkItem
{
    public string Id { get; } = issue.Number.ToString(CultureInfo.InvariantCulture);

    // Related issues can live in another repository, so this can't come from the workspace.
    public string WorkspacePath { get; } = issue.Repository?.FullName ?? string.Empty;

    public string Title => issue.Title;

    public string? Description => GiteaMapping.NullIfEmpty(issue.Body);

    public string Author => GiteaMapping.Author(issue.User);

    public IReadOnlyList<string> Labels { get; } = GiteaMapping.Labels(issue.Labels);

    public DateTime CreatedAt => issue.CreatedAt.UtcDateTime;

    public DateTime UpdatedAt => issue.UpdatedAt.UtcDateTime;

    public DateTime? ClosedAt => issue.ClosedAt?.UtcDateTime;

    public Uri Url { get; } = new(issue.HtmlUrl);

    public WorkItemKind Kind => WorkItemKind.Issue;

    public string? KindName => null;

    public WorkItemState State => issue.State == "closed" ? WorkItemState.Closed : WorkItemState.Open;

    public string StateName => issue.State;

    public string? StateReason => null;

    public string? Priority => null;

    public string? Iteration => issue.Milestone?.Title;

    public IReadOnlyList<string> Areas => [];

    public IReadOnlyList<string> Assignees { get; } = [.. (issue.Assignees ?? []).Select(user => user.Login)];

    private string ApiPath => $"repos/{WorkspacePath}/issues/{Id}";

    public Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default) => Task.FromResult<IWorkItem?>(null);

    public async IAsyncEnumerable<IWorkItem> GetChildrenAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Issues have no hierarchy.
        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }

    public async IAsyncEnumerable<IWorkItem> GetRelatedWorkItemsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var related = await Task.WhenAll(
            api.GetAllNumberedPagesAsync<IssueDto>($"{ApiPath}/dependencies", cancellationToken),
            api.GetAllNumberedPagesAsync<IssueDto>($"{ApiPath}/blocks", cancellationToken)).ConfigureAwait(false);

        // Pull requests can be dependencies too, and what can't be read is replaced by a placeholder without a repository.
        foreach (var other in related.SelectMany(issues => issues).Where(issue => issue is { Repository: not null, PullRequest: null }))
            yield return new GiteaWorkItem(api, other);
    }

    public async IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var events = await api.GetAllNumberedPagesAsync<TimelineEventDto>($"{ApiPath}/timeline", cancellationToken).ConfigureAwait(false);
        var links = events
            .Where(item => item is { RefAction: "closes", RefIssue: { PullRequest: not null, Repository: not null } })
            .Select(item => $"repos/{item.RefIssue!.Repository!.FullName}/pulls/{item.RefIssue.Number}")
            .Distinct();
        var pulls = await Task.WhenAll(links.Select(link => api.FindAsync<PullRequestDto>(link, cancellationToken))).ConfigureAwait(false);
        foreach (var pull in pulls.OfType<PullRequestDto>().OrderByDescending(pull => pull.CreatedAt))
        {
            // Only the source of a pull request can be without a repository.
            yield return new GiteaPullRequest(api, pull.Base.Repo!, pull);
        }
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // This resource has no pages.
        var comments = await api.GetAsync<List<CommentDto>>($"{ApiPath}/comments", cancellationToken).ConfigureAwait(false);
        foreach (var comment in comments)
            yield return GiteaMapping.Discussion(comment);
    }
}
