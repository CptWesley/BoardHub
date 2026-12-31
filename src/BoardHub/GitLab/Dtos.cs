namespace BoardHub.GitLab;

internal sealed class ProjectDto
{
    public long Id { get; set; }

    /// <summary>The name in the URL, unlike the display name, which can contain anything.</summary>
    public string Path { get; set; } = string.Empty;
    public string PathWithNamespace { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string WebUrl { get; set; } = string.Empty;
}

internal sealed class UserDto
{
    public string Username { get; set; } = string.Empty;
}

internal sealed class CommitDto
{
    public string Message { get; set; } = string.Empty;
}

/// <summary>An issue that a merge request closes or mentions.</summary>
internal sealed class LinkedIssueDto
{
    /// <summary>Null for issues in an external tracker, such as Jira.</summary>
    public int? Iid { get; set; }
    public string? WebUrl { get; set; }
}

internal sealed class ReferencesDto
{
    /// <summary>The path of the project and the number: "group/project!1".</summary>
    public string Full { get; set; } = string.Empty;
}

internal sealed class MergeRequestDto
{
    public int Iid { get; set; }
    public string WebUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string State { get; set; } = string.Empty;
    public bool Draft { get; set; }
    public UserDto? Author { get; set; }
    public List<string> Labels { get; set; } = [];
    public string SourceBranch { get; set; } = string.Empty;
    public string TargetBranch { get; set; } = string.Empty;
    public ReferencesDto References { get; set; } = new();

    // Self-managed instances can use another time zone than UTC.
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset? MergedAt { get; set; }

    /// <summary>The last commit on the source branch.</summary>
    public string? Sha { get; set; }

    /// <summary>Null when merging did not need a merge commit, as with fast-forward merges.</summary>
    public string? MergeCommitSha { get; set; }

    /// <summary>Null when the commits were not squashed.</summary>
    public string? SquashCommitSha { get; set; }
}

/// <summary>The response to a GraphQL query. Everything below is only used for GraphQL, which uses camel case.</summary>
internal sealed class QueryResponseDto
{
    public QueryDataDto? Data { get; set; }
    public List<QueryErrorDto>? Errors { get; set; }
}

internal sealed class QueryErrorDto
{
    public string Message { get; set; } = string.Empty;
}

/// <summary>Only has what was asked for. Whatever does not exist or can't be read is null, without an error.</summary>
internal sealed class QueryDataDto
{
    public QueryProjectDto? Project { get; set; }
    public QueryNamespaceDto? Namespace { get; set; }
}

internal sealed class QueryProjectDto
{
    public ConnectionDto<WorkItemDto>? WorkItems { get; set; }
    public QueryMergeRequestDto? MergeRequest { get; set; }
}

internal sealed class QueryMergeRequestDto
{
    public ConnectionDto<DiscussionDto>? Discussions { get; set; }
}

/// <summary>A project or a group.</summary>
internal sealed class QueryNamespaceDto
{
    public WorkItemDto? WorkItem { get; set; }
}

/// <summary>A page of a list.</summary>
internal sealed class ConnectionDto<T>
    where T : class
{
    public PageInfoDto? PageInfo { get; set; }
    public List<T?>? Nodes { get; set; }
}

internal sealed class PageInfoDto
{
    public bool HasNextPage { get; set; }
    public string? EndCursor { get; set; }
}

internal sealed class WorkItemDto
{
    public string Iid { get; set; } = string.Empty;
    public string WebUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string State { get; set; } = string.Empty;
    public UserDto? Author { get; set; }
    public WorkItemTypeDto? WorkItemType { get; set; }
    public PathDto? Namespace { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public FeaturesDto? Features { get; set; }
}

internal sealed class WorkItemTypeDto
{
    public string Name { get; set; } = string.Empty;
}

internal sealed class PathDto
{
    public string FullPath { get; set; } = string.Empty;
}

/// <summary>Each of these is null when the type of the work item does not support it.</summary>
internal sealed class FeaturesDto
{
    public LabelsFeatureDto? Labels { get; set; }
    public AssigneesFeatureDto? Assignees { get; set; }
    public MilestoneFeatureDto? Milestone { get; set; }
    public HierarchyFeatureDto? Hierarchy { get; set; }
    public LinkedItemsFeatureDto? LinkedItems { get; set; }
    public DevelopmentFeatureDto? Development { get; set; }
    public NotesFeatureDto? Notes { get; set; }
}

internal sealed class LabelsFeatureDto
{
    public ConnectionDto<TitleDto>? Labels { get; set; }
}

internal sealed class AssigneesFeatureDto
{
    public ConnectionDto<UserDto>? Assignees { get; set; }
}

internal sealed class MilestoneFeatureDto
{
    public TitleDto? Milestone { get; set; }
}

internal sealed class TitleDto
{
    public string Title { get; set; } = string.Empty;
}

internal sealed class HierarchyFeatureDto
{
    public WorkItemDto? Parent { get; set; }
    public ConnectionDto<WorkItemDto>? Children { get; set; }
}

internal sealed class LinkedItemsFeatureDto
{
    public ConnectionDto<LinkedItemDto>? LinkedItems { get; set; }
}

internal sealed class LinkedItemDto
{
    /// <summary>What this item is to the linked one: "blocks", "is_blocked_by" or "relates_to".</summary>
    public string? LinkType { get; set; }
    public WorkItemDto? WorkItem { get; set; }
}

internal sealed class DevelopmentFeatureDto
{
    public ConnectionDto<ClosingMergeRequestDto>? ClosingMergeRequests { get; set; }
    public ConnectionDto<MergeRequestReferenceDto>? RelatedMergeRequests { get; set; }
}

internal sealed class ClosingMergeRequestDto
{
    public MergeRequestReferenceDto? MergeRequest { get; set; }
}

internal sealed class MergeRequestReferenceDto
{
    public string Iid { get; set; } = string.Empty;
    public PathDto? Project { get; set; }
}

internal sealed class NotesFeatureDto
{
    public ConnectionDto<DiscussionDto>? Discussions { get; set; }
}

internal sealed class DiscussionDto
{
    public bool Resolvable { get; set; }
    public bool Resolved { get; set; }
    public ConnectionDto<NoteDto>? Notes { get; set; }
}

internal sealed class NoteDto
{
    public string Body { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public UserDto? Author { get; set; }

    /// <summary>Whether GitLab wrote it to record a change, such as an added label.</summary>
    public bool System { get; set; }

    /// <summary>Only present for comments on a diff.</summary>
    public PositionDto? Position { get; set; }
}

internal sealed class PositionDto
{
    public string? FilePath { get; set; }

    /// <summary>Null when the line was removed.</summary>
    public int? NewLine { get; set; }
    public int? OldLine { get; set; }
}
