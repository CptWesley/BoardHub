namespace BoardHub.Gitea.Internal;

internal sealed class RepositoryDto
{
    public string FullName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>Empty when there is none, like all other text.</summary>
    public string? Description { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;

    /// <summary>Whether there are no commits yet, in which case requests for pull requests fail.</summary>
    public bool Empty { get; set; }

    // Requests fail for what is disabled.
    public bool HasIssues { get; set; } = true;
    public bool HasPullRequests { get; set; } = true;
}

/// <summary>The repository of an issue, of which less is known.</summary>
internal sealed class RepositoryReferenceDto
{
    public string FullName { get; set; } = string.Empty;
}

internal sealed class UserDto
{
    public string Login { get; set; } = string.Empty;
}

internal sealed class NamedDto
{
    public string Name { get; set; } = string.Empty;
}

internal sealed class MilestoneDto
{
    public string Title { get; set; } = string.Empty;
}

internal sealed class CommitDto
{
    public string Sha { get; set; } = string.Empty;

    /// <summary>When the commit was committed, according to the clock of the committer.</summary>
    public DateTimeOffset Created { get; set; }
    public CommitDetailsDto Commit { get; set; } = new();
}

internal sealed class CommitDetailsDto
{
    public string Message { get; set; } = string.Empty;
}

// The time zone depends on the settings of the instance.
internal sealed class IssueDto
{
    public int Number { get; set; }

    /// <summary>Null for a dependency that the user is not allowed to see.</summary>
    public RepositoryReferenceDto? Repository { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string State { get; set; } = string.Empty;
    public UserDto? User { get; set; }
    public List<NamedDto>? Labels { get; set; }
    public List<UserDto>? Assignees { get; set; }
    public MilestoneDto? Milestone { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Only present when the issue is actually a pull request.</summary>
    public object? PullRequest { get; set; }
}

internal sealed class BranchDto
{
    /// <summary>The name of the branch, also after it was deleted.</summary>
    public string? Label { get; set; }

    /// <summary>The name of the branch, or "refs/pull/1/head" after it was deleted.</summary>
    public string Ref { get; set; } = string.Empty;
    public string Sha { get; set; } = string.Empty;

    /// <summary>Null when the repository was deleted, which can only happen to the source of a pull request.</summary>
    public RepositoryDto? Repo { get; set; }
}

internal sealed class PullRequestDto
{
    public int Number { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string State { get; set; } = string.Empty;
    public bool Draft { get; set; }
    public bool Merged { get; set; }
    public UserDto? User { get; set; }
    public List<NamedDto>? Labels { get; set; }
    public BranchDto Head { get; set; } = new();
    public BranchDto Base { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset? MergedAt { get; set; }
    public string? MergeCommitSha { get; set; }

    /// <summary>The commit that the source branch was created from.</summary>
    public string? MergeBase { get; set; }
}

/// <summary>Something that happened to an issue.</summary>
internal sealed class TimelineEventDto
{
    public string Type { get; set; } = string.Empty;

    /// <summary>The text of a comment. Other events use it for their own purposes.</summary>
    public string? Body { get; set; }

    /// <summary>What a reference from elsewhere does to the issue, such as "closes", "reopens" or "none".</summary>
    public string? RefAction { get; set; }

    /// <summary>The issue or pull request with the reference, whether in its description or in a comment.</summary>
    public IssueDto? RefIssue { get; set; }
}

internal sealed class CommentDto
{
    public UserDto? User { get; set; }
    public string? Body { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class ReviewDto
{
    public long Id { get; set; }
    public UserDto? User { get; set; }
    public string? Body { get; set; }
    public string State { get; set; } = string.Empty;
    public int CommentsCount { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
}

internal sealed class ReviewCommentDto
{
    public long Id { get; set; }
    public UserDto? User { get; set; }
    public string? Body { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string Path { get; set; } = string.Empty;

    /// <summary>The line in the new version of the file, or 0 when the comment is about the old version.</summary>
    public int Position { get; set; }

    /// <summary>The line in the old version of the file, or 0 when the comment is about the new version.</summary>
    public int OriginalPosition { get; set; }

    /// <summary>Who resolved the thread; null when it is not resolved.</summary>
    public UserDto? Resolver { get; set; }

    // Forgejo and older versions of Gitea lack the properties below.

    /// <summary>The first comment of the thread; null for the first comment itself.</summary>
    public long? InReplyToId { get; set; }

    /// <summary>Null when the line is no longer part of the diff.</summary>
    public int? Line { get; set; }
    public int? OriginalLine { get; set; }
}
