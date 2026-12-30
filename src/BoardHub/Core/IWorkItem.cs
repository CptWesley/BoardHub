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
    /// Gets the item directly above this one in the hierarchy, or null when there is none. Gitea and Forgejo have no hierarchy.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The parent, or null.</returns>
    public Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default);

    /// <summary>Streams the items directly below this one in the hierarchy. Gitea and Forgejo have no hierarchy.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The children, requested while enumerating.</returns>
    public IAsyncEnumerable<IWorkItem> GetChildrenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the items linked to this one outside the hierarchy, leaving out the ones that can't be read. On GitHub, these
    /// are the issues that block this one or are blocked by it. On Azure DevOps, these are the items behind every other type
    /// of link, such as related, predecessor or duplicate, except for links to other organizations. On GitLab, these are the
    /// linked items, whether they are related, blocking or blocked. On Gitea and Forgejo, these are the issues that this one
    /// depends on or that depend on it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The related items, requested while enumerating.</returns>
    public IAsyncEnumerable<IWorkItem> GetRelatedWorkItemsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the pull requests linked to this item, newest first and whatever their state, leaving out the ones that can't
    /// be read. GitHub does not allow this anonymously. GitHub, GitLab, Gitea and Forgejo only link the pull requests that close
    /// the issue when merged, not every pull request that mentions it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The linked pull requests, requested while enumerating.</returns>
    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(CancellationToken cancellationToken = default);
}
