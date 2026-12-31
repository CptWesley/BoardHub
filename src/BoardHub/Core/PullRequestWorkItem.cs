namespace BoardHub.Core;

/// <summary>A work item that is linked to a pull request.</summary>
/// <param name="workItem">The linked work item.</param>
/// <param name="relationships">What the pull request does to the work item.</param>
public sealed class PullRequestWorkItem(IWorkItem workItem, PullRequestRelationships relationships)
{
    /// <summary>The linked work item.</summary>
    public IWorkItem WorkItem { get; } = workItem;

    /// <summary>What the pull request does to the work item. Only has relationships that were asked for.</summary>
    public PullRequestRelationships Relationships { get; } = relationships;
}
