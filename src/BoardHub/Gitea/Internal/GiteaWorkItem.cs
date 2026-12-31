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

    // Issues have no hierarchy.
    public async IAsyncEnumerable<LinkedWorkItem> GetLinkedWorkItemsAsync(
        WorkItemRelationships filter = WorkItemRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = new LinkCollector<IWorkItem, WorkItemRelationships>(filter, this);
        var blockers = GetDependenciesAsync(links.Wants(WorkItemRelationships.Blocker), "dependencies", cancellationToken);
        var blocked = GetDependenciesAsync(links.Wants(WorkItemRelationships.Blocked), "blocks", cancellationToken);
        var timeline = GetTimelineAsync(
            links.Wants(WorkItemRelationships.Mentioning | WorkItemRelationships.Mentioned), cancellationToken);
        await Task.WhenAll(blockers, blocked, timeline).ConfigureAwait(false);

        AddIssues(WorkItemRelationships.Blocker, await blockers.ConfigureAwait(false));
        AddIssues(WorkItemRelationships.Blocked, await blocked.ConfigureAwait(false));

        var events = await timeline.ConfigureAwait(false);
        AddIssues(WorkItemRelationships.Mentioning, events.Select(item => item.RefIssue).OfType<IssueDto>());
        foreach (var (path, id) in FindReferences(events))
            links.Add(WorkItemRelationships.Mentioned, path, id);

        var linked = await links.ResolveAsync(
            (path, id) => GiteaLinks.FindWorkItemAsync(api, path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (item, relationships) in linked)
            yield return new LinkedWorkItem(item, relationships);

        void AddIssues(WorkItemRelationships relationship, IEnumerable<IssueDto> issues)
        {
            foreach (var other in issues.Where(other => other is { Repository: not null, PullRequest: null }))
                links.Add(relationship, new GiteaWorkItem(api, other));
        }
    }

    public async IAsyncEnumerable<LinkedPullRequest> GetPullRequestsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        const PullRequestRelationships fromTimeline = PullRequestRelationships.Closes | PullRequestRelationships.Reopens
            | PullRequestRelationships.Mentions | PullRequestRelationships.MentionedBy;
        var links = new LinkCollector<IPullRequest, PullRequestRelationships>(filter);
        var timeline = GetTimelineAsync(links.Wants(fromTimeline), cancellationToken);
        var blockers = GetDependenciesAsync(links.Wants(PullRequestRelationships.Blocks), "dependencies", cancellationToken);
        var blocked = GetDependenciesAsync(links.Wants(PullRequestRelationships.BlockedBy), "blocks", cancellationToken);
        await Task.WhenAll(timeline, blockers, blocked).ConfigureAwait(false);

        var events = await timeline.ConfigureAwait(false);
        foreach (var item in events)
        {
            var action = item.RefAction switch
            {
                "closes" => PullRequestRelationships.Closes,
                "reopens" => PullRequestRelationships.Reopens,
                _ => PullRequestRelationships.None,
            };
            AddPull(item.RefIssue, PullRequestRelationships.Mentions | action);
        }

        foreach (var (path, id) in FindReferences(events))
            links.Add(PullRequestRelationships.MentionedBy, path, id);
        foreach (var other in await blockers.ConfigureAwait(false))
            AddPull(other, PullRequestRelationships.Blocks);
        foreach (var other in await blocked.ConfigureAwait(false))
            AddPull(other, PullRequestRelationships.BlockedBy);

        var linked = await links.ResolveAsync(
            (path, id) => GiteaLinks.FindPullRequestAsync(api, path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (pull, relationships) in linked.OrderByDescending(link => link.Item.CreatedAt))
            yield return new LinkedPullRequest(pull, relationships);

        void AddPull(IssueDto? other, PullRequestRelationships relationships)
        {
            if (other is { Repository: { } repository, PullRequest: not null })
                links.Add(relationships, repository.FullName, other.Number.ToString(CultureInfo.InvariantCulture));
        }
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // This resource has no pages.
        var comments = await api.GetAsync<List<CommentDto>>($"repos/{WorkspacePath}/issues/{Id}/comments", cancellationToken).ConfigureAwait(false);
        foreach (var comment in comments)
            yield return GiteaMapping.Discussion(comment);
    }

    private Task<IEnumerable<IssueDto>> GetDependenciesAsync(bool isWanted, string direction, CancellationToken cancellationToken) =>
        isWanted
            ? GiteaLinks.GetDependenciesAsync(api, WorkspacePath, Id, direction, cancellationToken)
            : Task.FromResult<IEnumerable<IssueDto>>([]);

    private Task<List<TimelineEventDto>> GetTimelineAsync(bool isWanted, CancellationToken cancellationToken) =>
        isWanted ? GiteaLinks.GetTimelineAsync(api, WorkspacePath, Id, cancellationToken) : Task.FromResult<List<TimelineEventDto>>([]);

    /// <summary>Finds what the description and comments mention.</summary>
    private IEnumerable<(string WorkspacePath, string Id)> FindReferences(IEnumerable<TimelineEventDto> events) =>
        events
            .Where(item => item.Type == "comment")
            .Select(item => item.Body)
            .Prepend(issue.Body)
            .SelectMany(text => GiteaLinks.FindReferencesInMarkdown(text, WorkspacePath, issue.HtmlUrl))
            .Select(reference => (reference.WorkspacePath, reference.Number.ToString(CultureInfo.InvariantCulture)));
}
