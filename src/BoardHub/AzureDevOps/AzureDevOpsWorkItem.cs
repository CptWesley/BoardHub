using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.AzureDevOps;

internal sealed class AzureDevOpsWorkItem(
    AzureDevOpsOrganization organization,
    WorkItemDto item,
    WorkItemFields fields,
    WorkItemState state) : IWorkItem
{
    private const string ArtifactRelation = "ArtifactLink";

    private const string PullRequestUrlPrefix = "vstfs:///Git/PullRequestId/";

    public string Id { get; } = item.Id.ToString(CultureInfo.InvariantCulture);

    public string WorkspacePath => $"{organization.Name}/{fields.Project}";

    public string Title => fields.Title;

    public string? Description { get; } = fields.GetDescription();

    public string Author => fields.CreatedBy ?? string.Empty;

    public IReadOnlyList<string> Labels { get; } = fields.GetTags();

    public DateTime CreatedAt => fields.CreatedDate;

    public DateTime UpdatedAt => fields.ChangedDate;

    public DateTime? ClosedAt => fields.ClosedDate;

    public Uri Url { get; } = organization.WebUrl(fields.Project, $"/_workitems/edit/{item.Id}");

    public WorkItemKind Kind => Parsing.Kind(fields.Type);

    public string? KindName => fields.Type;

    public WorkItemState State => state;

    public string StateName => fields.State;

    public string? StateReason => fields.StateReason;

    public string? Priority => fields.Priority;

    public string? Iteration => fields.Iteration;

    public IReadOnlyList<string> Areas { get; } = fields.Area is { } area ? [area] : [];

    public IReadOnlyList<string> Assignees { get; } = fields.AssignedTo is { } assignee ? [assignee] : [];

    public async IAsyncEnumerable<LinkedWorkItem> GetLinkedWorkItemsAsync(
        WorkItemRelationships filter = WorkItemRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var references = (item.Relations ?? [])
            .Select(link => (link.Url, Relationship: AzureDevOpsLinks.GetRelationship(link.Rel) & filter))
            .Where(link => link.Relationship != WorkItemRelationships.None)
            .Select(link => (Id: LinkedId(link.Url), link.Relationship))
            .ToList();
        if ((filter & WorkItemRelationships.Mentioned) != 0)
        {
            references.AddRange((await FindMentionsAsync(cancellationToken).ConfigureAwait(false))
                .Where(mention => !mention.IsPullRequest && mention.Id != item.Id)
                .Select(mention => (mention.Id, WorkItemRelationships.Mentioned)));
        }

        // Items can be linked in several ways at once.
        var links = references.ToLookup(link => link.Id.ToString(CultureInfo.InvariantCulture), link => link.Relationship);
        var items = organization.GetWorkItemsAsync(
            [.. references.Select(link => link.Id).Distinct()], fields.Project, cancellationToken);
        await foreach (var linked in items.ConfigureAwait(false))
            yield return new LinkedWorkItem(linked, links[linked.Id].Aggregate((all, relationship) => all | relationship));
    }

    public async IAsyncEnumerable<LinkedPullRequest> GetPullRequestsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var references = new List<(int Id, PullRequestRelationships Relationship)>();
        if ((filter & PullRequestRelationships.Linked) != 0)
        {
            references.AddRange((item.Relations ?? [])
                .Where(link => link.Rel == ArtifactRelation && link.Url.StartsWith(PullRequestUrlPrefix, StringComparison.OrdinalIgnoreCase))
                .Select(link => (LinkedId(link.Url), PullRequestRelationships.Linked)));
        }

        if ((filter & PullRequestRelationships.MentionedBy) != 0)
        {
            references.AddRange((await FindMentionsAsync(cancellationToken).ConfigureAwait(false))
                .Where(mention => mention.IsPullRequest)
                .Select(mention => (mention.Id, PullRequestRelationships.MentionedBy)));
        }

        // Pull requests can live in another project than the work item, but their ids are unique within the organization.
        var links = references.ToLookup(link => link.Id, link => link.Relationship);
        var pulls = await Task.WhenAll(links.Select(link => organization.Api.FindAsync<PullRequestDto>(
            $"{organization.SharedPath(fields.Project)}/_apis/git/pullrequests/{link.Key}?api-version=7.1",
            cancellationToken))).ConfigureAwait(false);
        foreach (var pull in pulls.OfType<PullRequestDto>().OrderByDescending(pull => pull.PullRequestId))
        {
            yield return new LinkedPullRequest(
                new AzureDevOpsPullRequest(organization, pull.Repository.Project, pull),
                links[pull.PullRequestId].Aggregate((all, relationship) => all | relationship));
        }
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var comment in GetCommentsAsync(cancellationToken).ConfigureAwait(false))
            yield return new Discussion([new Comment(comment.CreatedDate, comment.CreatedBy?.DisplayName ?? string.Empty, comment.Text ?? string.Empty)]);
    }

    private async IAsyncEnumerable<WorkItemCommentDto> GetCommentsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string? continuationToken = null;
        do
        {
            var continuation = continuationToken is null ? string.Empty : $"&continuationToken={Uri.EscapeDataString(continuationToken)}";
            var page = await organization.Api.GetAsync<WorkItemCommentsDto>(
                $"{organization.UrlPath(fields.Project)}/_apis/wit/workItems/{Id}/comments?$top=200&order=asc{continuation}&api-version=7.1-preview.4",
                cancellationToken).ConfigureAwait(false);

            foreach (var comment in page.Comments)
                yield return comment;
            continuationToken = page.ContinuationToken;
        }
        while (!string.IsNullOrEmpty(continuationToken));
    }

    /// <summary>Finds what the description and comments mention.</summary>
    private async Task<List<(int Id, bool IsPullRequest)>> FindMentionsAsync(CancellationToken cancellationToken)
    {
        var mentions = AzureDevOpsLinks.FindReferences(Description, organization.Address).ToList();
        await foreach (var comment in GetCommentsAsync(cancellationToken).ConfigureAwait(false))
            mentions.AddRange(AzureDevOpsLinks.FindReferences(comment.Text, organization.Address));
        return mentions;
    }

    // The URL of a link ends with the id: https://dev.azure.com/organization/_apis/wit/workItems/42 for a work item,
    // vstfs:///Git/PullRequestId/project%2frepository%2f42 for a pull request.
    private static int LinkedId(string url)
    {
        var path = Uri.UnescapeDataString(url);
        return int.Parse(path.Substring(path.LastIndexOf('/') + 1), CultureInfo.InvariantCulture);
    }
}
