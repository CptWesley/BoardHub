namespace BoardHub.Core;

/// <summary>A plannable unit of work, such as an issue, ticket, task or epic.</summary>
public interface IWorkItem : IWorkspaceItem
{
    public WorkItemKind Kind { get; }

    /// <summary>The vendor's own name for the type of the item, or null when it has no type.</summary>
    public string? KindName { get; }

    public WorkItemState State { get; }

    /// <summary>The vendor's own name for the state, such as "In Review".</summary>
    public string StateName { get; }

    public IReadOnlyList<string> Assignees { get; }

    public DateTime UpdatedAt { get; }

    /// <summary>Gets the item directly above this one in the hierarchy, or null when there is none.</summary>
    public Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets the items directly below this one in the hierarchy.</summary>
    public Task<IReadOnlyList<IWorkItem>> GetChildrenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the items linked to this one outside the hierarchy, leaving out the ones that can't be read. On GitHub, these are
    /// the issues that block this one or are blocked by it. On Azure DevOps, these are the items behind every other type of
    /// link, such as related, predecessor or duplicate, except for links to other organizations.
    /// </summary>
    public Task<IReadOnlyList<IWorkItem>> GetRelatedWorkItemsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the pull requests linked to this item, newest first and whatever their state, leaving out the ones that can't be
    /// read. GitHub does not allow this anonymously, and only links the pull requests that close the issue when merged, not
    /// every pull request that mentions it.
    /// </summary>
    public Task<IReadOnlyList<IPullRequest>> GetPullRequestsAsync(CancellationToken cancellationToken = default);
}
