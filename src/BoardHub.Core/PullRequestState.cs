namespace BoardHub.Core;

public enum PullRequestState
{
    Open,
    Merged,

    /// <summary>Closed without being merged.</summary>
    Closed,
}
