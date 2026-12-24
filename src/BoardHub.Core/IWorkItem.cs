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
}
