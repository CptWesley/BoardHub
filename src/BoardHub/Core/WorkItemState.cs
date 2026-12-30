namespace BoardHub.Core;

/// <summary>Whether a work item still needs attention; see <see cref="IWorkItem.StateName"/> for the vendor's own state.</summary>
public enum WorkItemState
{
    /// <summary>Not finished yet, whether or not work has started.</summary>
    Open,

    /// <summary>Completed, or dropped without being completed.</summary>
    Closed,
}
