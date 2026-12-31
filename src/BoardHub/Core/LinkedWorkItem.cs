namespace BoardHub.Core;

/// <summary>A work item that is linked to another work item.</summary>
/// <param name="workItem">The linked item.</param>
/// <param name="relationships">What the linked item is to the other one.</param>
public sealed class LinkedWorkItem(IWorkItem workItem, WorkItemRelationships relationships)
{
    /// <summary>The linked item.</summary>
    public IWorkItem WorkItem { get; } = workItem;

    /// <summary>What the linked item is to the item it was requested from. Only has relationships that were asked for.</summary>
    public WorkItemRelationships Relationships { get; } = relationships;
}
