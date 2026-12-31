namespace BoardHub.Core;

/// <summary>
/// What a pull request does to a work item. The pull request always comes first, no matter which of the two the other was
/// requested from: with <see cref="Closes"/>, the pull request closes the work item. They can be linked in several ways at once.
/// </summary>
[Flags]
public enum PullRequestRelationships
{
    /// <summary>Not linked.</summary>
    None = 0,

    /// <summary>Merging the pull request closes the work item.</summary>
    Closes = 1 << 0,

    /// <summary>Merging the pull request opens the work item again.</summary>
    Reopens = 1 << 1,

    /// <summary>The pull request mentions the work item in its description or comments, which can also be to close it.</summary>
    Mentions = 1 << 2,

    /// <summary>The work item mentions the pull request in its description or comments.</summary>
    MentionedBy = 1 << 3,

    /// <summary>The pull request blocks the work item.</summary>
    Blocks = 1 << 4,

    /// <summary>The pull request is blocked by the work item.</summary>
    BlockedBy = 1 << 5,

    /// <summary>The two are linked, but the vendor does not tell whether merging the pull request closes the work item.</summary>
    Linked = 1 << 6,

    /// <summary>Every relationship.</summary>
    All = (1 << 7) - 1,
}
