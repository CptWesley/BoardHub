using BoardHub.Core;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.GitLab;

internal sealed class GitLabPullRequest(GitLabClient client, MergeRequestDto pull) : IPullRequest
{
    public string Id { get; } = pull.Iid.ToString(CultureInfo.InvariantCulture);

    // Merge requests that are found through an issue can live in another project, so this can't come from the workspace.
    public string WorkspacePath { get; } = pull.References.Full.Substring(0, Math.Max(0, pull.References.Full.LastIndexOf('!')));

    public string Title => pull.Title;

    public string? Description => pull.Description;

    public string Author => GitLabMapping.Author(pull.Author);

    public IReadOnlyList<string> Labels => pull.Labels;

    public DateTime CreatedAt => pull.CreatedAt.UtcDateTime;

    public DateTime? ClosedAt => (pull.MergedAt ?? pull.ClosedAt)?.UtcDateTime;

    public Uri Url { get; } = new(pull.WebUrl);

    // The remaining state is "locked", which is only used while merging.
    public PullRequestState State => pull.State switch
    {
        "merged" => PullRequestState.Merged,
        "closed" => PullRequestState.Closed,
        _ => PullRequestState.Open,
    };

    public bool IsDraft => pull.Draft;

    public string Repository => WorkspacePath.Substring(WorkspacePath.LastIndexOf('/') + 1);

    public string SourceBranch => pull.SourceBranch;

    public string TargetBranch => pull.TargetBranch;

    // Without a merge commit, the target branch was moved to the squashed commit or else to the last commit of the source branch.
    public string? MergeCommitHash =>
        State == PullRequestState.Merged ? pull.MergeCommitSha ?? pull.SquashCommitSha ?? pull.Sha : null;

    public async IAsyncEnumerable<IWorkItem> GetWorkItemsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // These lack the hierarchy and the name of the type, so only use them as links.
        var issues = await client.Rest.GetAllPagesAsync<ClosingIssueDto>(
            $"projects/{Uri.EscapeDataString(WorkspacePath)}/merge_requests/{Id}/closes_issues?per_page=100",
            cancellationToken).ConfigureAwait(false);
        var items = await Task.WhenAll(issues
            .Where(issue => issue is { Iid: not null, WebUrl: not null })
            .Select(issue => client.FindWorkItemAsync(
                GitLabAddress.GetWorkspacePath(new Uri(issue.WebUrl!), client.Root),
                issue.Iid!.Value,
                cancellationToken))).ConfigureAwait(false);
        foreach (var item in items.OfType<IWorkItem>())
            yield return item;
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var discussions = client.QueryPagesAsync(
            $$"""
            query($path: ID!, $number: String!, $after: String) {
              project(fullPath: $path) { mergeRequest(iid: $number) { {{GitLabClient.Discussions}} } }
            }
            """,
            new() { ["path"] = WorkspacePath, ["number"] = Id },
            data => data.Project?.MergeRequest?.Discussions,
            cancellationToken);
        await foreach (var discussion in discussions.ConfigureAwait(false))
        {
            if (GitLabMapping.Discussion(discussion) is { } converted)
                yield return converted;
        }
    }
}
