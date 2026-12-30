namespace BoardHub.Core;

/// <summary>A proposal to merge one branch into another; GitLab calls this a merge request.</summary>
public interface IPullRequest : IWorkspaceItem
{
    /// <summary>Whether the pull request is open, merged or closed.</summary>
    public PullRequestState State { get; }

    /// <summary>Whether the author marked the pull request as not ready to be merged.</summary>
    public bool IsDraft { get; }

    /// <summary>The name of the repository that is merged into.</summary>
    public string Repository { get; }

    /// <summary>The name of the branch with the changes, which can be in a fork.</summary>
    public string SourceBranch { get; }

    /// <summary>The name of the branch in <see cref="Repository"/> that is merged into.</summary>
    public string TargetBranch { get; }

    /// <summary>
    /// The full hash of the commit on <see cref="TargetBranch"/> that merging created, or the last one if there are several, as
    /// after a rebase. Null when the pull request is not merged.
    /// </summary>
    public string? MergeCommitHash { get; }

    /// <summary>
    /// Streams the work items linked to this pull request, leaving out the ones that can't be read. GitHub does not allow
    /// this anonymously. GitHub, GitLab, Gitea and Forgejo only link the issues that merging the pull request closes, not every
    /// issue it mentions.
    /// </summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The linked work items, requested while enumerating.</returns>
    public IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(CancellationToken cancellationToken = default);
}
