namespace BoardHub.Core;

/// <summary>
/// A container of work items and pull requests: a GitHub, Gitea or Forgejo repository, a GitLab project, an Azure DevOps
/// project or a repository in such a project.
/// Work items on Azure DevOps belong to the project, so a repository there has all work items of its project, but only its own
/// pull requests.
/// </summary>
public interface IWorkspace
{
    /// <summary>The path that <see cref="IPlatform.GetWorkspaceAsync"/> accepts.</summary>
    public string Path { get; }

    /// <summary>The name of the repository or project, without its owner or organization.</summary>
    public string Name { get; }

    /// <summary>The description of the workspace, or null when it has none.</summary>
    public string? Description { get; }

    /// <summary>The address of the workspace in the vendor's web interface.</summary>
    public Uri Url { get; }

    /// <summary>Streams the work items, newest first. Pages are requested while enumerating.</summary>
    /// <param name="state">Only return items in this state, or null for all items.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The work items in the given state.</returns>
    public IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(WorkItemState? state = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a work item, or null when it does not exist.</summary>
    /// <param name="id">The <see cref="IWorkspaceItem.Id"/> of the work item.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The work item, or null.</returns>
    /// <exception cref="ArgumentException">The identifier is not a positive number.</exception>
    public Task<IWorkItem?> GetWorkItemAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the work items that contain every word of a text in their title or description, in any order. GitHub also
    /// searches comments, returns the best matches first and stops after 1000 results. Other vendors return the
    /// newest items first. GitLab only finds whole words, and so do some instances of Gitea and Forgejo.
    /// </summary>
    /// <param name="text">
    /// The words to search for, separated by white space. Search operators of the vendor have no special meaning.
    /// </param>
    /// <param name="state">Only return items in this state, or null for all items.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The matching work items, requested while enumerating.</returns>
    /// <exception cref="ArgumentException">
    /// The text contains no letters or digits. Thrown by the call itself, not while enumerating.
    /// </exception>
    public IAsyncEnumerable<IWorkItem> SearchWorkItemsAsync(
        string text, WorkItemState? state = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the work items that are linked to a commit itself, leaving out the ones that can't be read. On Azure
    /// DevOps, these are the items with a link to the commit. On other vendors, these are the issues that the message of the
    /// commit closes with a keyword, such as "Fixes #1". Empty when there are none or the commit does not exist.
    /// </summary>
    /// <remarks>
    /// Items that are only linked to a pull request with the commit are not included; use
    /// <see cref="GetPullRequestsByCommitAsync"/> to find those.
    /// </remarks>
    /// <param name="commitHash">The hash of the commit, as in <see cref="GetPullRequestsByCommitAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The linked work items, requested while enumerating.</returns>
    /// <exception cref="ArgumentException">
    /// The hash does not have the format the vendor expects. Thrown by the call itself, not while enumerating.
    /// </exception>
    public IAsyncEnumerable<IWorkItem> GetWorkItemsByCommitAsync(string commitHash, CancellationToken cancellationToken = default);

    /// <summary>Streams the pull requests, newest first. Pages are requested while enumerating.</summary>
    /// <param name="state">Only return pull requests in this state, or null for all pull requests.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The pull requests in the given state.</returns>
    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(PullRequestState? state = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a pull request, or null when it does not exist.</summary>
    /// <param name="id">The <see cref="IWorkspaceItem.Id"/> of the pull request.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The pull request, or null.</returns>
    /// <exception cref="ArgumentException">The identifier is not a positive number.</exception>
    public Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the pull requests that merge a branch into another one, newest first. On GitHub, branches in forks are only
    /// included when the fork has the same owner as the workspace. On Gitea, branches in forks are not included.
    /// </summary>
    /// <param name="branch">The name of the branch, as in <see cref="IPullRequest.SourceBranch"/>.</param>
    /// <param name="state">Only return pull requests in this state, or null for all pull requests.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The pull requests from the branch, requested while enumerating.</returns>
    /// <exception cref="ArgumentException">The name is empty. Thrown by the call itself, not while enumerating.</exception>
    public IAsyncEnumerable<IPullRequest> GetPullRequestsBySourceBranchAsync(
        string branch, PullRequestState? state = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the pull requests that contain a commit or whose merge created it, newest first. Empty when there are none or
    /// the commit does not exist. On Gitea and Forgejo, this takes a request for most pull requests of the workspace, so stop
    /// enumerating when one is enough.
    /// </summary>
    /// <param name="commitHash">
    /// The hash of the commit. A full hash works everywhere. All vendors but Azure DevOps also accept an abbreviated one, but
    /// GitHub treats it as not existing when it matches several commits.
    /// </param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The pull requests with the commit, requested while enumerating.</returns>
    /// <exception cref="ArgumentException">
    /// The hash does not have the format the vendor expects. Thrown by the call itself, not while enumerating.
    /// </exception>
    public IAsyncEnumerable<IPullRequest> GetPullRequestsByCommitAsync(string commitHash, CancellationToken cancellationToken = default);
}
