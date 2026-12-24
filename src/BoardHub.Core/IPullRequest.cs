namespace BoardHub.Core;

/// <summary>A proposal to merge one branch into another; GitLab calls this a merge request.</summary>
public interface IPullRequest : IWorkspaceItem
{
    public PullRequestState State { get; }

    public bool IsDraft { get; }

    /// <summary>The name of the repository that is merged into.</summary>
    public string Repository { get; }

    public string SourceBranch { get; }

    public string TargetBranch { get; }

    /// <summary>
    /// Streams the work items linked to this pull request, leaving out the ones that can't be read. GitHub does not allow
    /// this anonymously, and only links the issues that merging the pull request closes, not every issue it mentions.
    /// </summary>
    public IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(CancellationToken cancellationToken = default);
}
