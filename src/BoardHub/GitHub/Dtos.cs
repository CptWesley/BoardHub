using System.Text.Json.Serialization;

namespace BoardHub.GitHub;

internal sealed class RepositoryDto
{
    public string FullName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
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
    public CommitDetailsDto Commit { get; set; } = new();
}

internal sealed class CommitDetailsDto
{
    public string Message { get; set; } = string.Empty;
}

internal sealed class IssueSearchDto
{
    /// <summary>Whether the search took too long, so that matches can be missing.</summary>
    public bool IncompleteResults { get; set; }
    public List<IssueDto> Items { get; set; } = [];
}

internal sealed class BranchDto
{
    public string Ref { get; set; } = string.Empty;

    /// <summary>Null when the repository was deleted, which can only happen to the source of a pull request.</summary>
    public RepositoryDto? Repo { get; set; }
}

internal sealed class IssueDto
{
    public int Number { get; set; }
    public string RepositoryUrl { get; set; } = string.Empty;
    public string HtmlUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string State { get; set; } = string.Empty;
    public string? StateReason { get; set; }
    public UserDto? User { get; set; }
    public List<NamedDto> Labels { get; set; } = [];
    public List<UserDto> Assignees { get; set; } = [];
    public NamedDto? Type { get; set; }
    public MilestoneDto? Milestone { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    /// <summary>Only present when the issue is actually a pull request.</summary>
    public object? PullRequest { get; set; }
}

internal sealed class PullRequestDto
{
    public int Number { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string State { get; set; } = string.Empty;
    public bool Draft { get; set; }
    public UserDto? User { get; set; }
    public List<NamedDto> Labels { get; set; } = [];
    public BranchDto Head { get; set; } = new();
    public BranchDto Base { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime? MergedAt { get; set; }

    /// <summary>The result of a test merge until the pull request is merged.</summary>
    public string? MergeCommitSha { get; set; }
}

/// <summary>The response to a GraphQL query for links. Unlike the REST API, GraphQL uses camel case.</summary>
internal sealed class LinksResponseDto
{
    public LinksDataDto? Data { get; set; }
    public List<GraphQLErrorDto>? Errors { get; set; }
}

internal sealed class GraphQLErrorDto
{
    public string Message { get; set; } = string.Empty;
}

internal sealed class LinksDataDto
{
    public LinksRepositoryDto? Repository { get; set; }
}

/// <summary>Only has the item that was asked for.</summary>
internal sealed class LinksRepositoryDto
{
    [JsonPropertyName("pullRequest")]
    public PullRequestLinksDto? PullRequest { get; set; }

    public IssueLinksDto? Issue { get; set; }
}

internal sealed class PullRequestLinksDto
{
    [JsonPropertyName("closingIssuesReferences")]
    public LinkConnectionDto? ClosingIssuesReferences { get; set; }
}

internal sealed class IssueLinksDto
{
    [JsonPropertyName("closedByPullRequestsReferences")]
    public LinkConnectionDto? ClosedByPullRequestsReferences { get; set; }

    [JsonPropertyName("subIssues")]
    public LinkConnectionDto? SubIssues { get; set; }

    [JsonPropertyName("trackedIssues")]
    public LinkConnectionDto? TrackedIssues { get; set; }

    [JsonPropertyName("trackedInIssues")]
    public LinkConnectionDto? TrackedInIssues { get; set; }

    [JsonPropertyName("duplicateOf")]
    public LinkDto? DuplicateOf { get; set; }

    /// <summary>Only the events that mark an issue as a duplicate.</summary>
    [JsonPropertyName("timelineItems")]
    public DuplicateEventConnectionDto? TimelineItems { get; set; }

    public LinkDto? Parent { get; set; }
}

internal sealed class LinkConnectionDto
{
    public List<LinkDto?>? Nodes { get; set; }
}

internal sealed class DuplicateEventConnectionDto
{
    public List<DuplicateEventDto?>? Nodes { get; set; }
}

internal sealed class DuplicateEventDto
{
    /// <summary>The issue that was marked, which has no number when it is a pull request.</summary>
    public LinkDto? Duplicate { get; set; }
}

/// <summary>A linked issue or pull request.</summary>
internal sealed class LinkDto
{
    /// <summary>Only requested for issues that were marked as a duplicate, as that can be undone.</summary>
    [JsonPropertyName("duplicateOf")]
    public LinkDto? DuplicateOf { get; set; }

    public int Number { get; set; }
    public LinkRepositoryDto Repository { get; set; } = new();
}

internal sealed class LinkRepositoryDto
{
    [JsonPropertyName("nameWithOwner")]
    public string NameWithOwner { get; set; } = string.Empty;
}

/// <summary>Something that happened to an issue or pull request.</summary>
internal sealed class TimelineEventDto
{
    /// <summary>The text of a comment or review; null for other events.</summary>
    public string? Body { get; set; }

    /// <summary>What mentions the issue or pull request, whether in its description or in a comment; null for other events.</summary>
    public TimelineSourceDto? Source { get; set; }
}

internal sealed class TimelineSourceDto
{
    public IssueDto? Issue { get; set; }
}

internal sealed class CommentDto
{
    public UserDto? User { get; set; }
    public string? Body { get; set; }
    public DateTime CreatedAt { get; set; }
}

internal sealed class ReviewDto
{
    public UserDto? User { get; set; }
    public string? Body { get; set; }

    /// <summary>Null while the review is still being written.</summary>
    public DateTime? SubmittedAt { get; set; }
}

internal sealed class ReviewCommentDto
{
    public long Id { get; set; }

    /// <summary>The first comment of the thread; null for the first comment itself.</summary>
    public long? InReplyToId { get; set; }
    public UserDto? User { get; set; }
    public string? Body { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Path { get; set; } = string.Empty;

    /// <summary>Null when the line is no longer part of the diff.</summary>
    public int? Line { get; set; }
    public int? OriginalLine { get; set; }
}
