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

    public async IAsyncEnumerable<LinkedWorkItem> GetLinkedWorkItemsAsync(
        WorkItemRelationships filter = WorkItemRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = new LinkCollector<IWorkItem, WorkItemRelationships>(filter, this);
        var parent = _hasRestHierarchy && links.Wants(WorkItemRelationships.Parent)
            ? api.FindAsync<IssueDto>($"{ApiPath}/parent", cancellationToken)
            : Task.FromResult<IssueDto?>(null);
        var children = GetIssuesAsync(_hasRestHierarchy ? WorkItemRelationships.Child : WorkItemRelationships.None, "sub_issues");
        var blockers = GetIssuesAsync(WorkItemRelationships.Blocker, "dependencies/blocked_by");
        var blocked = GetIssuesAsync(WorkItemRelationships.Blocked, "dependencies/blocking");
        var timeline = links.Wants(WorkItemRelationships.Mentioning | WorkItemRelationships.Mentioned)
            ? GitHubLinks.GetTimelineAsync(api, WorkspacePath, Id, cancellationToken)
            : Task.FromResult<(List<IssueDto>, List<string>)>(([], []));
        await Task.WhenAll(parent, children, blockers, blocked, timeline).ConfigureAwait(false);

        if (await parent.ConfigureAwait(false) is { } found)
            links.Add(WorkItemRelationships.Parent, new GitHubWorkItem(api, found));
        AddIssues(WorkItemRelationships.Child, await children.ConfigureAwait(false));

        // GraphQL refuses anonymous requests. Servers don't have task lists.
        if (!api.IsAnonymous)
        {
            var relationships = WorkItemRelationships.Original | WorkItemRelationships.Duplicate
                | (_hasRestHierarchy
                    ? WorkItemRelationships.Tracking | WorkItemRelationships.Tracked
                    : WorkItemRelationships.Parent | WorkItemRelationships.Child);
            await GitHubLinks.AddWorkItemLinksAsync(
                api, WorkspacePath, issue.Number, links, relationships, cancellationToken).ConfigureAwait(false);
        }

        AddIssues(WorkItemRelationships.Blocker, await blockers.ConfigureAwait(false));
        AddIssues(WorkItemRelationships.Blocked, await blocked.ConfigureAwait(false));

        var (sources, comments) = await timeline.ConfigureAwait(false);
        AddIssues(WorkItemRelationships.Mentioning, sources.Where(source => source.PullRequest is null));
        foreach (var (path, id) in FindReferences(comments))
            links.Add(WorkItemRelationships.Mentioned, path, id);

        var linked = await links.ResolveAsync(
            (path, id) => GitHubLinks.FindWorkItemAsync(api, path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (item, relationships) in linked)
            yield return new LinkedWorkItem(item, relationships);

        Task<List<IssueDto>> GetIssuesAsync(WorkItemRelationships relationship, string path) =>
            links.Wants(relationship)
                ? api.GetAllPagesAsync<IssueDto>($"{ApiPath}/{path}?per_page=100", cancellationToken)
                : Task.FromResult<List<IssueDto>>([]);

        void AddIssues(WorkItemRelationships relationship, IEnumerable<IssueDto> issues)
        {
            foreach (var other in issues)
                links.Add(relationship, new GitHubWorkItem(api, other));
        }
    }

    public async IAsyncEnumerable<LinkedPullRequest> GetPullRequestsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = new LinkCollector<IPullRequest, PullRequestRelationships>(filter);

        // This needs GraphQL, which refuses anonymous requests.
        if (!api.IsAnonymous && links.Wants(PullRequestRelationships.Closes))
        {
            var closing = await GitHubLinks.GetClosingPullRequestsAsync(
                api, WorkspacePath, issue.Number, cancellationToken).ConfigureAwait(false);
            foreach (var link in closing)
                links.Add(PullRequestRelationships.Closes, link.Repository.NameWithOwner, link.Number.ToString(CultureInfo.InvariantCulture));
        }

        if (links.Wants(PullRequestRelationships.Mentions | PullRequestRelationships.MentionedBy))
        {
            var (sources, comments) = await GitHubLinks.GetTimelineAsync(api, WorkspacePath, Id, cancellationToken).ConfigureAwait(false);
            foreach (var source in sources.Where(source => source.PullRequest is not null).Select(source => new GitHubWorkItem(api, source)))
                links.Add(PullRequestRelationships.Mentions, source.WorkspacePath, source.Id);
            foreach (var (path, id) in FindReferences(comments))
                links.Add(PullRequestRelationships.MentionedBy, path, id);
        }

        var linked = await links.ResolveAsync(
            (path, id) => GitHubLinks.FindPullRequestAsync(api, path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (pull, relationships) in linked.OrderByDescending(link => link.Item.CreatedAt))
            yield return new LinkedPullRequest(pull, relationships);
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var comments = api.GetPagedAsync<CommentDto>($"{ApiPath}/comments?per_page=100", cancellationToken);
        await foreach (var comment in comments.ConfigureAwait(false))
            yield return GitHubMapping.Discussion(comment);
    }

    /// <summary>Finds what the description and comments mention.</summary>
    private IEnumerable<(string WorkspacePath, string Id)> FindReferences(IEnumerable<string> comments) =>
        comments.Prepend(issue.Body).SelectMany(text => GitHubLinks.FindReferences(text, WorkspacePath, Url));
}
