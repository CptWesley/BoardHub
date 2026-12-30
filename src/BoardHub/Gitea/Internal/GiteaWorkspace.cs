using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Runtime.CompilerServices;

namespace BoardHub.Gitea.Internal;

internal sealed class GiteaWorkspace(WebApiClient api, RepositoryDto repository) : IWorkspace
{
    /// <summary>How many pull requests to search for a commit at the same time.</summary>
    private const int MaxConcurrentSearches = 10;

    /// <summary>Leaves out what is expensive to compute.</summary>
    private const string CommitOptions = "stat=false&verification=false&files=false";

    /// <summary>How far the clock of a committer can be ahead of that of the instance.</summary>
    private static readonly TimeSpan ClockMargin = TimeSpan.FromDays(1);

    public string Path => repository.FullName;

    public string Name => repository.Name;

    public string? Description => GiteaMapping.NullIfEmpty(repository.Description);

    public Uri Url { get; } = new(repository.HtmlUrl);

    public IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(
        WorkItemState? state = null, CancellationToken cancellationToken = default) =>
        ListWorkItemsAsync(state, [], cancellationToken);

    // Not an iterator itself, so that an invalid text is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> SearchWorkItemsAsync(
        string text, WorkItemState? state = null, CancellationToken cancellationToken = default) =>
        ListWorkItemsAsync(state, [.. Parsing.SearchWords(text).Select(TrimPunctuation)], cancellationToken);

    /// <summary>Streams the issues with all of the words, or every issue when there are none.</summary>
    private async IAsyncEnumerable<IWorkItem> ListWorkItemsAsync(
        WorkItemState? state,
        IReadOnlyList<string> words,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!repository.HasIssues)
            yield break;

        var filter = state switch
        {
            WorkItemState.Open => "open",
            WorkItemState.Closed => "closed",
            _ => "all",
        };

        // How several words are combined depends on the version and the search engine of the instance: some only find them next to
        // each other. So let it search for the longest, which likely has the fewest matches, and check the others here. That also
        // leaves out matches in comments.
        var query = words.Count == 0 ? string.Empty : $"&q={Uri.EscapeDataString(words.OrderByDescending(word => word.Length).First())}";
        var issues = api.GetPagedAsync<IssueDto>($"repos/{Path}/issues?type=issues&state={filter}{query}&limit=50", cancellationToken);
        await foreach (var issue in issues.ConfigureAwait(false))
        {
            if (words.All(word => Contains(issue.Title, word) || Contains(issue.Body, word)))
                yield return new GiteaWorkItem(api, issue);
        }
    }

    public async Task<IWorkItem?> GetWorkItemAsync(string id, CancellationToken cancellationToken = default)
    {
        var issue = await api.FindAsync<IssueDto>(
            $"repos/{Path}/issues/{Parsing.ItemNumber(id)}", cancellationToken).ConfigureAwait(false);
        return issue is null || issue.PullRequest is not null ? null : new GiteaWorkItem(api, issue);
    }

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> GetWorkItemsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        FindWorkItemsByCommitAsync(CommitHash(commitHash), cancellationToken);

    private async IAsyncEnumerable<IWorkItem> FindWorkItemsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var commit = await FindCommitAsync(hash, cancellationToken).ConfigureAwait(false);
        if (commit is null)
            yield break;

        var references = GiteaLinks.FindClosingReferences(commit.Commit.Message, repository);
        foreach (var issue in await GiteaLinks.GetIssuesAsync(api, references, cancellationToken).ConfigureAwait(false))
            yield return new GiteaWorkItem(api, issue);
    }

    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        PullRequestState? state = null, CancellationToken cancellationToken = default) =>
        FilterPullRequestsAsync(state, null, cancellationToken);

    // Not an iterator itself, so that an invalid name is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsBySourceBranchAsync(
        string branch, PullRequestState? state = null, CancellationToken cancellationToken = default) =>
        FilterPullRequestsAsync(state, Parsing.BranchName(branch), cancellationToken);

    private async IAsyncEnumerable<IPullRequest> FilterPullRequestsAsync(
        PullRequestState? state,
        string? branch,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // To Gitea, merged is a form of closed.
        var filter = state switch
        {
            null => "all",
            PullRequestState.Open => "open",
            _ => "closed",
        };

        var head = branch is null ? string.Empty : $"&head={Uri.EscapeDataString(branch)}";
        await foreach (var pull in ListPullRequestsAsync($"state={filter}{head}", cancellationToken).ConfigureAwait(false))
        {
            // Older versions ignore the name of the branch.
            var pullRequest = new GiteaPullRequest(api, repository, pull);
            if ((state is null || pullRequest.State == state) && (branch is null || pullRequest.SourceBranch == branch))
                yield return pullRequest;
        }
    }

    private async IAsyncEnumerable<PullRequestDto> ListPullRequestsAsync(
        string filter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (repository.Empty || !repository.HasPullRequests)
            yield break;

        var pulls = api.GetPagedAsync<PullRequestDto?>($"repos/{Path}/pulls?{filter}&limit=50", cancellationToken);
        await foreach (var pull in pulls.ConfigureAwait(false))
        {
            // Forgejo returns null for pull requests that it fails to read.
            if (pull is not null)
                yield return pull;
        }
    }

    public async Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default)
    {
        var pull = await api.FindAsync<PullRequestDto>(
            $"repos/{Path}/pulls/{Parsing.ItemNumber(id)}", cancellationToken).ConfigureAwait(false);
        return pull is null ? null : new GiteaPullRequest(api, repository, pull);
    }

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        FindPullRequestsByCommitAsync(CommitHash(commitHash), cancellationToken);

    /// <summary>
    /// Searches the commits of every pull request, as Gitea can only find the one that a merge commit belongs to. Searches a few
    /// at the same time, but returns them in order.
    /// </summary>
    private async IAsyncEnumerable<IPullRequest> FindPullRequestsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var commit = await FindCommitAsync(hash, cancellationToken).ConfigureAwait(false);
        if (commit is null)
            yield break;

        var searches = new Queue<(PullRequestDto Pull, Task<bool> HasCommit)>();
        await foreach (var pull in ListPullRequestsAsync("state=all", cancellationToken).ConfigureAwait(false))
        {
            searches.Enqueue((pull, HasCommitAsync(pull, commit, cancellationToken)));
            if (searches.Count < MaxConcurrentSearches)
                continue;

            var (oldest, hasCommit) = searches.Dequeue();
            if (await hasCommit.ConfigureAwait(false))
                yield return new GiteaPullRequest(api, repository, oldest);
        }

        foreach (var (pull, hasCommit) in searches)
        {
            if (await hasCommit.ConfigureAwait(false))
                yield return new GiteaPullRequest(api, repository, pull);
        }
    }

    /// <summary>Whether a pull request contains a commit, or merging it created the commit.</summary>
    private async Task<bool> HasCommitAsync(PullRequestDto pull, CommitDto commit, CancellationToken cancellationToken)
    {
        if (pull.Head.Sha == commit.Sha || (pull.Merged && pull.MergeCommitSha == commit.Sha))
            return true;

        // The commit can't be in a pull request that was closed before it was created, or that started from it.
        if ((pull.MergedAt ?? pull.ClosedAt) < commit.Created - ClockMargin
            || string.IsNullOrEmpty(pull.Head.Sha)
            || string.IsNullOrEmpty(pull.MergeBase)
            || pull.MergeBase == commit.Sha)
        {
            return false;
        }

        // Forgejo can't list the commits of the pull request itself once its target branch is deleted.
        var commits = api.GetPagedAsync<CommitDto>(
            $"repos/{Path}/commits?sha={pull.Head.Sha}&not={pull.MergeBase}&{CommitOptions}&limit=50", cancellationToken);
        await foreach (var other in commits.ConfigureAwait(false))
        {
            if (other.Sha == commit.Sha)
                return true;
        }

        return false;
    }

    private Task<CommitDto?> FindCommitAsync(string hash, CancellationToken cancellationToken) =>
        api.FindAsync<CommitDto>($"repos/{Path}/git/commits/{hash}?{CommitOptions}", cancellationToken);

    // From the shortest abbreviation Git allows to a full SHA-256 hash; SHA-1 hashes have 40 characters.
    private static string CommitHash(string hash) => Parsing.CommitHash(hash, 4, 64);

    /// <summary>Removes what is not indexed, or what the search engine can take for an operator, such as a minus.</summary>
    private static string TrimPunctuation(string word)
    {
        var start = 0;
        var end = word.Length;
        while (!char.IsLetterOrDigit(word[start]))
            start++;
        while (!char.IsLetterOrDigit(word[end - 1]))
            end--;
        return word.Substring(start, end - start);
    }

    private static bool Contains(string? text, string word) => text?.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
}
