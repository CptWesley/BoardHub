using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Net;
using System.Runtime.CompilerServices;

namespace BoardHub.GitLab;

internal sealed class GitLabWorkspace(GitLabClient client, ProjectDto project) : IWorkspace
{
    public string Path => project.PathWithNamespace;

    // Not the display name, so that this is the same name as that of the repository of a pull request.
    public string Name => project.Path;

    public string? Description => project.Description;

    public Uri Url { get; } = new(project.WebUrl);

    private string ApiPath => $"projects/{project.Id}";

    public IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(
        WorkItemState? state = null, CancellationToken cancellationToken = default) =>
        ListWorkItemsAsync(state, null, cancellationToken);

    // Not an iterator itself, so that an invalid text is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> SearchWorkItemsAsync(
        string text, WorkItemState? state = null, CancellationToken cancellationToken = default) =>
        ListWorkItemsAsync(state, string.Join(" ", Parsing.SearchWords(text)), cancellationToken);

    private async IAsyncEnumerable<IWorkItem> ListWorkItemsAsync(
        WorkItemState? state,
        string? search,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filter = state switch
        {
            WorkItemState.Open => "opened",
            WorkItemState.Closed => "closed",
            _ => null,
        };

        // GitLab searches titles and descriptions by default.
        var items = client.QueryPagesAsync(
            $$"""
            query($path: ID!, $state: IssuableState, $search: String, $after: String) {
              project(fullPath: $path) {
                workItems(first: 100, after: $after, state: $state, search: $search, sort: CREATED_DESC) {
                  {{GitLabClient.PageInfo}} nodes { {{GitLabClient.WorkItemFields}} }
                }
              }
            }
            """,
            new() { ["path"] = Path, ["state"] = filter, ["search"] = search },
            data => data.Project?.WorkItems,
            cancellationToken);
        await foreach (var item in items.ConfigureAwait(false))
            yield return new GitLabWorkItem(client, item);
    }

    public Task<IWorkItem?> GetWorkItemAsync(string id, CancellationToken cancellationToken = default) =>
        client.FindWorkItemAsync(Path, Parsing.ItemNumber(id), cancellationToken);

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> GetWorkItemsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        FindWorkItemsByCommitAsync(CommitHash(commitHash), cancellationToken);

    private async IAsyncEnumerable<IWorkItem> FindWorkItemsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var commit = await client.Rest.FindAsync<CommitDto>(
            $"{ApiPath}/repository/commits/{hash}", cancellationToken).ConfigureAwait(false);
        if (commit is null)
            yield break;

        var links = GitLabLinks.FindClosingReferences(commit.Message, Path, client.Root);
        var items = await Task.WhenAll(links.Select(link =>
            client.FindWorkItemAsync(link.WorkspacePath, link.Number, cancellationToken))).ConfigureAwait(false);
        foreach (var item in items.OfType<IWorkItem>())
            yield return item;
    }

    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        PullRequestState? state = null, CancellationToken cancellationToken = default) =>
        ListPullRequestsAsync(state, string.Empty, cancellationToken);

    // Not an iterator itself, so that an invalid name is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsBySourceBranchAsync(
        string branch, PullRequestState? state = null, CancellationToken cancellationToken = default) =>
        ListPullRequestsAsync(state, $"&source_branch={Uri.EscapeDataString(Parsing.BranchName(branch))}", cancellationToken);

    /// <summary>Streams the merge requests that match an extra filter, which starts with an ampersand.</summary>
    private async IAsyncEnumerable<IPullRequest> ListPullRequestsAsync(
        PullRequestState? state,
        string filter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stateName = state switch
        {
            PullRequestState.Open => "opened",
            PullRequestState.Merged => "merged",
            PullRequestState.Closed => "closed",
            _ => "all",
        };

        var pulls = client.Rest.GetPagedAsync<MergeRequestDto>(
            $"{ApiPath}/merge_requests?state={stateName}{filter}&per_page=100", cancellationToken);
        await foreach (var pull in pulls.ConfigureAwait(false))
            yield return new GitLabPullRequest(client, pull);
    }

    public Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default) =>
        client.FindPullRequestAsync(Path, $"{Parsing.ItemNumber(id)}", cancellationToken);

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        FindPullRequestsByCommitAsync(CommitHash(commitHash), cancellationToken);

    private async IAsyncEnumerable<IPullRequest> FindPullRequestsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<MergeRequestDto> pulls;
        try
        {
            pulls = await client.Rest.GetAllPagesAsync<MergeRequestDto>(
                $"{ApiPath}/repository/commits/{hash}/merge_requests?per_page=100", cancellationToken).ConfigureAwait(false);
        }
        catch (PlatformException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // The commit does not exist.
            yield break;
        }

        foreach (var pull in pulls.OrderByDescending(pull => pull.CreatedAt))
            yield return new GitLabPullRequest(client, pull);
    }

    // From the shortest abbreviation GitLab recognizes to a full SHA-256 hash; SHA-1 hashes have 40 characters.
    private static string CommitHash(string hash) => Parsing.CommitHash(hash, 7, 64);
}
