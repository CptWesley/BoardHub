namespace BoardHub.Core;

/// <summary>How far a pull request has come.</summary>
public enum PullRequestState
{
    /// <summary>Neither merged nor closed yet. Includes drafts.</summary>
    Open,

    /// <summary>Completed by merging it into the target branch.</summary>
    Merged,

    /// <summary>Closed without being merged.</summary>
    Closed,
}
