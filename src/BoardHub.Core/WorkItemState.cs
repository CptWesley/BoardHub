namespace BoardHub.Core;

public enum WorkItemState
{
    /// <summary>Not finished yet, whether or not work has started.</summary>
    Open,

    /// <summary>Completed, or dropped without being completed.</summary>
    Closed,
}
