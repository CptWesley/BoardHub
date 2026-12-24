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
        var parents = await organization.GetWorkItemsAsync(RelatedIds(ParentRelation), cancellationToken).ConfigureAwait(false);
        return parents.FirstOrDefault();
    }

    public async Task<IReadOnlyList<IWorkItem>> GetChildrenAsync(CancellationToken cancellationToken = default) =>
        await organization.GetWorkItemsAsync(RelatedIds(ChildRelation), cancellationToken).ConfigureAwait(false);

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

    // The URL of a relation ends with the id: https://dev.azure.com/organization/_apis/wit/workItems/42
    private List<int> RelatedIds(string relation) =>
    [
        .. (item.Relations ?? [])
            .Where(candidate => candidate.Rel == relation)
            .Select(candidate => int.Parse(candidate.Url.Substring(candidate.Url.LastIndexOf('/') + 1), CultureInfo.InvariantCulture)),
    ];
}
