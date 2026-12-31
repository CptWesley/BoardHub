using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.GitHub;

internal sealed class GitHubPullRequest(WebApiClient api, RepositoryDto repository, PullRequestDto pull) : IPullRequest
{
    public string Id { get; } = pull.Number.ToString(CultureInfo.InvariantCulture);

    public string WorkspacePath => repository.FullName;

    public string Title => pull.Title;

    public string? Description => pull.Body;

    public string Author => GitHubMapping.Author(pull.User);

    public IReadOnlyList<string> Labels { get; } = [.. pull.Labels.Select(label => label.Name)];

    public DateTime CreatedAt => pull.CreatedAt;

    public DateTime? ClosedAt => pull.ClosedAt;

    public Uri Url { get; } = new(pull.HtmlUrl);

    public PullRequestState State => pull switch
    {
        { MergedAt: not null } => PullRequestState.Merged,
        { State: "closed" } => PullRequestState.Closed,
        _ => PullRequestState.Open,
    };

    public bool IsDraft => pull.Draft;

    public string Repository => repository.Name;

    public string SourceBranch => pull.Head.Ref;

    public string TargetBranch => pull.Base.Ref;

    public string? MergeCommitHash => State == PullRequestState.Merged ? pull.MergeCommitSha : null;

    public async IAsyncEnumerable<PullRequestWorkItem> GetWorkItemsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = new LinkCollector<IWorkItem, PullRequestRelationships>(filter);

        // This needs GraphQL, which refuses anonymous requests.
        if (!api.IsAnonymous && links.Wants(PullRequestRelationships.Closes))
        {
            var closed = await GitHubLinks.GetClosingIssuesAsync(api, WorkspacePath, pull.Number, cancellationToken).ConfigureAwait(false);
            foreach (var link in closed)
                links.Add(PullRequestRelationships.Closes, link.Repository.NameWithOwner, link.Number.ToString(CultureInfo.InvariantCulture));
        }

        if (links.Wants(PullRequestRelationships.Mentions | PullRequestRelationships.MentionedBy))
        {
            var (sources, comments) = await GitHubLinks.GetTimelineAsync(api, WorkspacePath, Id, cancellationToken).ConfigureAwait(false);
            foreach (var (path, id) in comments.Prepend(pull.Body).SelectMany(text => GitHubLinks.FindReferences(text, WorkspacePath, Url)))
                links.Add(PullRequestRelationships.Mentions, path, id);
            foreach (var source in sources.Where(source => source.PullRequest is null))
                links.Add(PullRequestRelationships.MentionedBy, new GitHubWorkItem(api, source));
        }

        var linked = await links.ResolveAsync(
            (path, id) => GitHubLinks.FindWorkItemAsync(api, path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (item, relationships) in linked)
            yield return new PullRequestWorkItem(item, relationships);
    }

    /// <summary>GitHub spreads the conversation over three resources: plain comments, review summaries and review threads.</summary>
    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var root = $"repos/{WorkspacePath}";
        var comments = api.GetAllPagesAsync<CommentDto>($"{root}/issues/{Id}/comments?per_page=100", cancellationToken);
        var reviews = api.GetAllPagesAsync<ReviewDto>($"{root}/pulls/{Id}/reviews?per_page=100", cancellationToken);
        var reviewComments = api.GetAllPagesAsync<ReviewCommentDto>($"{root}/pulls/{Id}/comments?per_page=100", cancellationToken);
        await Task.WhenAll(comments, reviews, reviewComments).ConfigureAwait(false);

        var discussions = new List<IDiscussion>();
        discussions.AddRange((await comments.ConfigureAwait(false)).Select(GitHubMapping.Discussion));

        foreach (var review in await reviews.ConfigureAwait(false))
        {
            if (review.SubmittedAt is { } submittedAt && !string.IsNullOrEmpty(review.Body))
                discussions.Add(new Discussion([GitHubMapping.Comment(submittedAt, review.User, review.Body)]));
        }

        foreach (var thread in (await reviewComments.ConfigureAwait(false)).GroupBy(comment => comment.InReplyToId ?? comment.Id))
        {
            var ordered = thread.OrderBy(comment => comment.CreatedAt).ToList();
            discussions.Add(new Discussion(
                [.. ordered.Select(comment => GitHubMapping.Comment(comment.CreatedAt, comment.User, comment.Body))],
                // The REST API does not expose whether a review thread is resolved.
                isResolved: null,
                ordered[0].Path,
                ordered[0].Line ?? ordered[0].OriginalLine));
        }

        foreach (var discussion in discussions.OrderBy(discussion => discussion.Comments[0].Timestamp))
            yield return discussion;
    }
}
