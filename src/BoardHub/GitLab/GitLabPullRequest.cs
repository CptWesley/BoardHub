using BoardHub.Core;
using BoardHub.Core.Internal;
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

    public async IAsyncEnumerable<PullRequestWorkItem> GetWorkItemsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = new LinkCollector<IWorkItem, PullRequestRelationships>(filter);
        await AddIssuesAsync(PullRequestRelationships.Closes, "closes_issues").ConfigureAwait(false);
        await AddIssuesAsync(PullRequestRelationships.Mentions, "related_issues").ConfigureAwait(false);
        if (links.Wants(PullRequestRelationships.MentionedBy))
        {
            var discussions = new List<DiscussionDto>();
            await foreach (var discussion in QueryDiscussionsAsync(cancellationToken).ConfigureAwait(false))
                discussions.Add(discussion);

            var references = GitLabMapping.Notes(discussions)
                .Where(note => note.System && GitLabLinks.GetRelationship(note.Body) == WorkItemRelationships.Mentioning)
                .SelectMany(note => GitLabLinks.FindReferences(note.Body, WorkspacePath, isGroup: false, client.Root));
            foreach (var (path, id, _) in references.Where(reference => !reference.IsPullRequest))
                links.Add(PullRequestRelationships.MentionedBy, path, id);
        }

        var linked = await links.ResolveAsync(
            (path, id) => client.FindWorkItemAsync(path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (item, relationships) in linked)
            yield return new PullRequestWorkItem(item, relationships);

        async Task AddIssuesAsync(PullRequestRelationships relationship, string list)
        {
            if (!links.Wants(relationship))
                return;

            // These lack the hierarchy and the name of the type, so only use them as links.
            var issues = await client.Rest.GetAllPagesAsync<LinkedIssueDto>(
                $"projects/{Uri.EscapeDataString(WorkspacePath)}/merge_requests/{Id}/{list}?per_page=100",
                cancellationToken).ConfigureAwait(false);
            foreach (var issue in issues)
            {
                if (issue is { Iid: { } number, WebUrl: { } url })
                {
                    links.Add(
                        relationship,
                        GitLabAddress.GetWorkspacePath(new Uri(url), client.Root),
                        number.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var discussion in QueryDiscussionsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (GitLabMapping.Discussion(discussion) is { } converted)
                yield return converted;
        }
    }

    private IAsyncEnumerable<DiscussionDto> QueryDiscussionsAsync(CancellationToken cancellationToken) => client.QueryPagesAsync(
        $$"""
        query($path: ID!, $number: String!, $after: String) {
          project(fullPath: $path) { mergeRequest(iid: $number) { {{GitLabClient.Discussions}} } }
        }
        """,
        new() { ["path"] = WorkspacePath, ["number"] = Id },
        data => data.Project?.MergeRequest?.Discussions,
        cancellationToken);
}
