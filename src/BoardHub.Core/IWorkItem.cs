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
    /// </summary>
    public string? StateReason { get; }

    /// <summary>
    /// When the item is accepted as done, as stored by the vendor: Markdown or HTML. Null when there are none, and always on
    /// GitHub, where they can only be part of the description.
    /// </summary>
    public string? AcceptanceCriteria { get; }

    /// <summary>
    /// How to reproduce a bug, as stored by the vendor: Markdown or HTML. Null when there are no such steps, and always on
    /// GitHub. A bug on Azure DevOps usually has these instead of a description, in which case
    /// <see cref="IWorkspaceItem.Description"/> returns them too.
    /// </summary>
    public string? ReproductionSteps { get; }

    /// <summary>
    /// The importance of the item, where 1 is the highest, or null when it is not set. Always null on GitHub, which has no
    /// priorities by default.
    /// </summary>
    public int? Priority { get; }

    /// <summary>
    /// When the item is planned, or null when it is not: the title of the milestone on GitHub, the backslash-separated path of
    /// the iteration on Azure DevOps.
    /// </summary>
    public string? Iteration { get; }

    /// <summary>
    /// The part of the product or the team the item belongs to: the backslash-separated path of the area on Azure DevOps.
    /// Always null on GitHub, which only has labels for this.
    /// </summary>
    public string? Area { get; }

    /// <summary>Who the item is assigned to: logins on GitHub, at most one display name on Azure DevOps.</summary>
    public IReadOnlyList<string> Assignees { get; }

    /// <summary>When the item was last changed.</summary>
    public DateTime UpdatedAt { get; }

    /// <summary>Gets the item directly above this one in the hierarchy, or null when there is none.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The parent, or null.</returns>
    public Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default);

    /// <summary>Streams the items directly below this one in the hierarchy.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The children, requested while enumerating.</returns>
    public IAsyncEnumerable<IWorkItem> GetChildrenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the items linked to this one outside the hierarchy, leaving out the ones that can't be read. On GitHub, these
    /// are the issues that block this one or are blocked by it. On Azure DevOps, these are the items behind every other type
    /// of link, such as related, predecessor or duplicate, except for links to other organizations.
    /// </summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The related items, requested while enumerating.</returns>
    public IAsyncEnumerable<IWorkItem> GetRelatedWorkItemsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the pull requests linked to this item, newest first and whatever their state, leaving out the ones that can't
    /// be read. GitHub does not allow this anonymously, and only links the pull requests that close the issue when merged,
    /// not every pull request that mentions it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The linked pull requests, requested while enumerating.</returns>
    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(CancellationToken cancellationToken = default);
}
