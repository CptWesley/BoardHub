namespace BoardHub.Core;

/// <summary>A container of work items and pull requests: a GitHub repository or an Azure DevOps project.</summary>
public interface IWorkspace
{
    /// <summary>The path that <see cref="IPlatform.GetWorkspaceAsync"/> accepts.</summary>
    public string Path { get; }

    public string Name { get; }

    public string? Description { get; }

    /// <summary>The address of the workspace in the vendor's web interface.</summary>
    public Uri Url { get; }

    /// <summary>Streams the work items, newest first. Pages are requested while enumerating.</summary>
    /// <param name="state">Only return items in this state, or null for all items.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(WorkItemState? state = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a work item, or null when it does not exist.</summary>
    public Task<IWorkItem?> GetWorkItemAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Streams the pull requests, newest first. Pages are requested while enumerating.</summary>
    /// <param name="state">Only return pull requests in this state, or null for all pull requests.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(PullRequestState? state = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a pull request, or null when it does not exist.</summary>
    public Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the pull requests that contain a commit or whose merge created it, newest first. Empty when there are none or
    /// the commit does not exist.
    /// </summary>
    /// <param name="commitHash">
    /// The hash of the commit. A full hash works everywhere. GitHub also accepts an abbreviated one, but treats it as not
    /// existing when it matches several commits.
    /// </param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <exception cref="ArgumentException">
    /// The hash does not have the format the vendor expects. Thrown by the call itself, not while enumerating.
    /// </exception>
    public IAsyncEnumerable<IPullRequest> GetPullRequestsByCommitAsync(string commitHash, CancellationToken cancellationToken = default);
}
