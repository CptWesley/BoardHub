using System.Globalization;
using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.AzureDevOps;

internal sealed class AzureDevOpsWorkItem(
    AzureDevOpsOrganization organization,
    WorkItemDto item,
    WorkItemFields fields,
    WorkItemState state) : IWorkItem
{
    private const string ParentRelation = "System.LinkTypes.Hierarchy-Reverse";
    private const string ChildRelation = "System.LinkTypes.Hierarchy-Forward";
    private const string ArtifactRelation = "ArtifactLink";

    /// <summary>Links to work items in other organizations, whose ids mean something else here.</summary>
    private const string RemoteRelationPrefix = "System.LinkTypes.Remote.";

    private const string PullRequestUrlPrefix = "vstfs:///Git/PullRequestId/";

    public string Id { get; } = item.Id.ToString(CultureInfo.InvariantCulture);

    public string WorkspacePath => $"{organization.Name}/{fields.Project}";

    public string Title => fields.Title;

    public string? Description => fields.Description;

    public string Author => fields.CreatedBy ?? "";

    public IReadOnlyList<string> Labels { get; } = fields.Tags;

    public DateTime CreatedAt => fields.CreatedDate;

    public DateTime UpdatedAt => fields.ChangedDate;

    public DateTime? ClosedAt => fields.ClosedDate;

    public Uri Url { get; } = organization.WebUrl(fields.Project, $"/_workitems/edit/{item.Id}");

    public WorkItemKind Kind => Parsing.Kind(fields.Type);

    public string? KindName => fields.Type;

    public WorkItemState State => state;

    public string StateName => fields.State;

    public IReadOnlyList<string> Assignees { get; } = fields.AssignedTo is { } assignee ? [assignee] : [];

    public async Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default)
    {
        var parents = await organization.GetWorkItemsAsync(LinkedIds(link => link.Rel == ParentRelation), cancellationToken).ConfigureAwait(false);
        return parents.FirstOrDefault();
    }

    public async Task<IReadOnlyList<IWorkItem>> GetChildrenAsync(CancellationToken cancellationToken = default) =>
        await organization.GetWorkItemsAsync(LinkedIds(link => link.Rel == ChildRelation), cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<IWorkItem>> GetRelatedWorkItemsAsync(CancellationToken cancellationToken = default) =>
        await organization.GetWorkItemsAsync(LinkedIds(IsRelatedWorkItem), cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<IPullRequest>> GetPullRequestsAsync(CancellationToken cancellationToken = default)
    {
        var ids = LinkedIds(link =>
            link.Rel == ArtifactRelation && link.Url.StartsWith(PullRequestUrlPrefix, StringComparison.OrdinalIgnoreCase));

        // Pull requests can live in another project than the work item, but their ids are unique within the organization.
        var pulls = await Task.WhenAll(ids.Select(id => organization.Api.FindAsync<PullRequestDto>(
            $"{organization.UrlPath()}/_apis/git/pullrequests/{id}?api-version=7.1", cancellationToken))).ConfigureAwait(false);
        return
        [
            .. pulls
                .OfType<PullRequestDto>()
                .OrderByDescending(pull => pull.PullRequestId)
                .Select(pull => new AzureDevOpsPullRequest(organization, pull.Repository.Project, pull)),
        ];
    }

    public async Task<IReadOnlyList<IDiscussion>> GetDiscussionsAsync(CancellationToken cancellationToken = default)
    {
        var discussions = new List<IDiscussion>();
        string? continuationToken = null;
        do
        {
            var continuation = continuationToken is null ? "" : $"&continuationToken={Uri.EscapeDataString(continuationToken)}";
            var page = await organization.Api.GetAsync<WorkItemCommentsDto>(
                $"{organization.UrlPath(fields.Project)}/_apis/wit/workItems/{Id}/comments?$top=200&order=asc{continuation}&api-version=7.1-preview.4",
                cancellationToken).ConfigureAwait(false);

            discussions.AddRange(page.Comments.Select(comment => new Discussion(
                [new Comment(comment.CreatedDate, comment.CreatedBy?.DisplayName ?? "", comment.Text ?? "")])));
            continuationToken = page.ContinuationToken;
        }
        while (!string.IsNullOrEmpty(continuationToken));

        return discussions;
    }

    // Projects can define their own link types, so recognize the relations that are something else instead.
    private static bool IsRelatedWorkItem(RelationDto link) =>
        link.Rel is not (ParentRelation or ChildRelation or ArtifactRelation or "AttachedFile" or "Hyperlink")
        && !link.Rel.StartsWith(RemoteRelationPrefix, StringComparison.Ordinal);

    // The URL of a link ends with the id: https://dev.azure.com/organization/_apis/wit/workItems/42 for a work item,
    // vstfs:///Git/PullRequestId/project%2frepository%2f42 for a pull request. Items can be linked in several ways at once.
    private List<int> LinkedIds(Func<RelationDto, bool> predicate) =>
    [
        .. (item.Relations ?? [])
            .Where(predicate)
            .Select(link => Uri.UnescapeDataString(link.Url))
            .Select(url => int.Parse(url.Substring(url.LastIndexOf('/') + 1), CultureInfo.InvariantCulture))
            .Distinct(),
    ];
}
