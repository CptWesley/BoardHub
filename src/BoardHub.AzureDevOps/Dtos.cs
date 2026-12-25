using System.Text.Json;

namespace BoardHub.AzureDevOps;

internal sealed class ListDto<T>
{
    public List<T> Value { get; set; } = [];
}

internal sealed class ProjectDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

internal sealed class IdentityDto
{
    public string DisplayName { get; set; } = string.Empty;
}

internal sealed class WorkItemTypeDto
{
    public string Name { get; set; } = string.Empty;
    public List<WorkItemStateDto> States { get; set; } = [];
}

internal sealed class WorkItemStateDto
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Proposed, InProgress, Resolved, Completed or Removed, however the project named its states.</summary>
    public string Category { get; set; } = string.Empty;
}

internal sealed class QueryResultDto
{
    public List<WorkItemReferenceDto> WorkItems { get; set; } = [];
}

internal sealed class WorkItemReferenceDto
{
    public int Id { get; set; }
}

internal sealed class ArtifactQueryResultDto
{
    /// <summary>The work items by the address of the artifact they link to.</summary>
    public Dictionary<string, List<WorkItemReferenceDto>> ArtifactUrisQueryResult { get; set; } = [];
}

internal sealed class WorkItemDto
{
    public int Id { get; set; }
    public Dictionary<string, JsonElement> Fields { get; set; } = [];

    /// <summary>Null when the item has no relations.</summary>
    public List<RelationDto>? Relations { get; set; }
}

internal sealed class RelationDto
{
    public string Rel { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}

internal sealed class WorkItemCommentsDto
{
    public List<WorkItemCommentDto> Comments { get; set; } = [];
    public string? ContinuationToken { get; set; }
}

internal sealed class WorkItemCommentDto
{
    public string? Text { get; set; }
    public IdentityDto? CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; }
}

internal sealed class RepositoryDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDisabled { get; set; }
    public ProjectDto Project { get; set; } = new();
}

internal sealed class LabelDto
{
    public string Name { get; set; } = string.Empty;
}

internal sealed class PullRequestDto
{
    public int PullRequestId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsDraft { get; set; }
    public IdentityDto? CreatedBy { get; set; }
    public DateTime CreationDate { get; set; }
    public DateTime? ClosedDate { get; set; }
    public string SourceRefName { get; set; } = string.Empty;
    public string TargetRefName { get; set; } = string.Empty;
    public RepositoryDto Repository { get; set; } = new();

    /// <summary>The last attempt to merge, which is only a test until the pull request is completed. Null without one.</summary>
    public CommitReferenceDto? LastMergeCommit { get; set; }

    /// <summary>Null when the pull request has no labels.</summary>
    public List<LabelDto>? Labels { get; set; }
}

internal sealed class CommitReferenceDto
{
    public string CommitId { get; set; } = string.Empty;
}

internal sealed class PullRequestQueryDto
{
    /// <summary>Per query, the pull requests by commit hash. Commits without pull requests are left out.</summary>
    public List<Dictionary<string, List<PullRequestDto>>> Results { get; set; } = [];
}

internal sealed class ResourceReferenceDto
{
    public string Id { get; set; } = string.Empty;
}

internal sealed class ThreadDto
{
    public string? Status { get; set; }
    public bool IsDeleted { get; set; }
    public ThreadContextDto? ThreadContext { get; set; }
    public List<ThreadCommentDto> Comments { get; set; } = [];
}

internal sealed class ThreadContextDto
{
    public string? FilePath { get; set; }
    public PositionDto? RightFileStart { get; set; }
    public PositionDto? LeftFileStart { get; set; }
}

internal sealed class PositionDto
{
    public int Line { get; set; }
}

internal sealed class ThreadCommentDto
{
    public string? Content { get; set; }
    public string? CommentType { get; set; }
    public bool IsDeleted { get; set; }
    public IdentityDto? Author { get; set; }
    public DateTime PublishedDate { get; set; }
}
