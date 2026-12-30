using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Runtime.CompilerServices;

namespace BoardHub.GitHub;

internal sealed class GitHubWorkspace(WebApiClient api, RepositoryDto repository) : IWorkspace
{
    public string Path => repository.FullName;

    public string Name => repository.Name;

    public string? Description => repository.Description;

    public Uri Url { get; } = new(repository.HtmlUrl);

    public async IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(
        WorkItemState? state = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var filter = state switch
        {
            WorkItemState.Open => "open",
            WorkItemState.Closed => "closed",
            _ => "all",
        };

        var issues = api.GetPagedAsync<IssueDto>($"repos/{Path}/issues?state={filter}&per_page=100", cancellationToken);
        await foreach (var issue in issues.ConfigureAwait(false))
        {
            // GitHub lists every pull request as an issue too.
            if (issue.PullRequest is null)
                yield return new GitHubWorkItem(api, issue);
        }
    }

    // Not an iterator itself, so that an invalid text is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> SearchWorkItemsAsync(
        string text, WorkItemState? state = null, CancellationToken cancellationToken = default)
    {
        var filter = state switch
        {
            WorkItemState.Open => " state:open",
            WorkItemState.Closed => " state:closed",
            _ => string.Empty,
        };

        // Quoted words can't be operators or qualifiers, which could extend the search to other repositories.
        var words = string.Join(" ", Parsing.SearchWords(text).Select(word => $"\"{word}\""));
        return FindWorkItemsAsync($"{words} repo:{Path} is:issue{filter}", cancellationToken);
    }

    private async IAsyncEnumerable<IWorkItem> FindWorkItemsAsync(
        string query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var issues = api.GetPagedAsync<IssueSearchDto, IssueDto>(
            $"search/issues?q={Uri.EscapeDataString(query)}&per_page=100",
            page => page.Items,
            isCacheable: page => !page.IncompleteResults,
            cancellationToken);
        await foreach (var issue in issues.ConfigureAwait(false))
            yield return new GitHubWorkItem(api, issue);
    }

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> GetWorkItemsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        FindWorkItemsByCommitAsync(CommitHash(commitHash), cancellationToken);

    private async IAsyncEnumerable<IWorkItem> FindWorkItemsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        CommitDto? commit;
        try
        {
            commit = await api.FindAsync<CommitDto>($"repos/{Path}/commits/{hash}", cancellationToken).ConfigureAwait(false);
        }
        catch (PlatformException exception) when (IsUnknownCommit(exception))
        {
            yield break;
        }

        if (commit is null)
            yield break;

        var links = GitHubLinks.FindClosingReferences(commit.Commit.Message, Path);
        var issues = await Task.WhenAll(links.Select(link => api.FindAsync<IssueDto>(
            $"repos/{link.WorkspacePath}/issues/{link.Number}", cancellationToken))).ConfigureAwait(false);
        foreach (var issue in issues.OfType<IssueDto>().Where(issue => issue.PullRequest is null))
            yield return new GitHubWorkItem(api, issue);
    }

    public async Task<IWorkItem?> GetWorkItemAsync(string id, CancellationToken cancellationToken = default)
    {
        var issue = await api.FindAsync<IssueDto>(
            $"repos/{Path}/issues/{Parsing.ItemNumber(id)}", cancellationToken).ConfigureAwait(false);
        return issue is null || issue.PullRequest is not null ? null : new GitHubWorkItem(api, issue);
    }

    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        PullRequestState? state = null, CancellationToken cancellationToken = default) =>
        ListPullRequestsAsync(state, null, cancellationToken);

    // Not an iterator itself, so that an invalid name is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsBySourceBranchAsync(
        string branch, PullRequestState? state = null, CancellationToken cancellationToken = default) =>
        ListPullRequestsAsync(state, Parsing.BranchName(branch), cancellationToken);

    private async IAsyncEnumerable<IPullRequest> ListPullRequestsAsync(
        PullRequestState? state,
        string? branch,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filter = state switch
        {
            null => "all",
            PullRequestState.Open => "open",
            _ => "closed",
        };

        var owner = Parsing.WorkspacePath(Path, "owner/repository").First;
        var head = branch is null ? string.Empty : $"&head={Uri.EscapeDataString($"{owner}:{branch}")}";
        var pulls = api.GetPagedAsync<PullRequestDto>($"repos/{Path}/pulls?state={filter}{head}&per_page=100", cancellationToken);
        await foreach (var pull in pulls.ConfigureAwait(false))
        {
            // To GitHub, merged is a form of closed.
            var pullRequest = new GitHubPullRequest(api, repository, pull);
            // GitHub returns every pull request when it does not understand the name of the branch.
            if ((state is null || pullRequest.State == state) && (branch is null || pullRequest.SourceBranch == branch))
                yield return pullRequest;
        }
    }

    public async Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default)
    {
        var pull = await api.FindAsync<PullRequestDto>(
            $"repos/{Path}/pulls/{Parsing.ItemNumber(id)}", cancellationToken).ConfigureAwait(false);
        return pull is null ? null : new GitHubPullRequest(api, repository, pull);
    }

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        FindPullRequestsByCommitAsync(CommitHash(commitHash), cancellationToken);

    private async IAsyncEnumerable<IPullRequest> FindPullRequestsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<PullRequestDto> pulls;
        try
        {
            pulls = await api.GetAllPagesAsync<PullRequestDto>(
                $"repos/{Path}/commits/{hash}/pulls?per_page=100", cancellationToken).ConfigureAwait(false);
        }
        catch (PlatformException exception) when (IsUnknownCommit(exception))
        {
            yield break;
        }

        // For a commit in a fork, GitHub returns the pull requests of the upstream repository.
        foreach (var pull in pulls.OrderByDescending(pull => pull.CreatedAt))
            yield return new GitHubPullRequest(api, pull.Base.Repo ?? repository, pull);
    }

    // From the shortest abbreviation Git allows to a full SHA-256 hash; SHA-1 hashes have 40 characters.
    private static string CommitHash(string hash) => Parsing.CommitHash(hash, 4, 64);

    /// <summary>Unlike for other resources, GitHub does not report that a commit does not exist with 404.</summary>
    private static bool IsUnknownCommit(PlatformException exception) => (int?)exception.StatusCode == 422;
}
