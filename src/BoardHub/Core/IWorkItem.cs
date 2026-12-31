namespace BoardHub.Core;

/// <summary>A plannable unit of work, such as an issue, ticket, task or epic.</summary>
public interface IWorkItem : IWorkspaceItem
{
    /// <summary>The vendor-agnostic type of the item.</summary>
    public WorkItemKind Kind { get; }

    /// <summary>The vendor's own name for the type of the item, or null when it has no type.</summary>
    public string? KindName { get; }

    /// <summary>Whether the item is open or closed.</summary>
    public WorkItemState State { get; }

    /// <summary>The vendor's own name for the state, such as "In Review".</summary>
    public string StateName { get; }

    /// <summary>
    /// The vendor's own reason for the state, or null when it has none. On GitHub, this tells whether a closed issue was
    /// "completed", "not_planned" or a "duplicate". On Azure DevOps, the reasons depend on the type of the item.
    /// Always null on GitLab, Gitea and Forgejo.
    /// </summary>
    public string? StateReason { get; }

    /// <summary>
    /// The vendor's own name for the importance of the item, or null when it is not set. On Azure DevOps, this is a number of
    /// which 1 is the highest. Always null on other vendors, which have no priorities by default.
    /// </summary>
    public string? Priority { get; }

    /// <summary>
    /// When the item is planned, or null when it is not: the backslash-separated path of the iteration on Azure DevOps, the title
    /// of the milestone on other vendors.
    /// </summary>
    public string? Iteration { get; }

    /// <summary>
    /// The parts of the product or the teams the item belongs to: at most one on Azure DevOps, which is the backslash-separated
    /// path of the area. Always empty on other vendors, which only have labels for this.
    /// </summary>
    public IReadOnlyList<string> Areas { get; }

    /// <summary>Who the item is assigned to: at most one display name on Azure DevOps, logins on other vendors.</summary>
    public IReadOnlyList<string> Assignees { get; }

    /// <summary>When the item was last changed.</summary>
    public DateTime UpdatedAt { get; }

    /// <summary>
    /// Streams the work items linked to this one, each of them once, leaving out the ones that can't be read. The order is that
    /// of the vendor, and differs per relationship. Relationships that the vendor does not have are never returned, nor are the
    /// ones it does not reveal without authentication when the platform has none; the README lists both. Mentions of other items
    /// are found by searching the description and comments, which takes a request for every item that is mentioned.
    /// </summary>
    /// <param name="filter">The relationships to look for. Requests that are only needed for others are not sent.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The linked items, requested while enumerating.</returns>
    public IAsyncEnumerable<LinkedWorkItem> GetLinkedWorkItemsAsync(
        WorkItemRelationships filter = WorkItemRelationships.All, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the pull requests linked to this item, each of them once, newest first and whatever their state, leaving out the
    /// ones that can't be read. Without authentication, GitHub does not reveal which pull requests close the item, so these are
    /// left out as well.
    /// </summary>
    /// <param name="filter">The relationships to look for. Requests that are only needed for others are not sent.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The linked pull requests, requested while enumerating.</returns>
    public IAsyncEnumerable<LinkedPullRequest> GetPullRequestsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All, CancellationToken cancellationToken = default);
}
