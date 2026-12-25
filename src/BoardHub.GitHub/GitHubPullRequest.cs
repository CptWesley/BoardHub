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

    public async IAsyncEnumerable<IWorkItem> GetWorkItemsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = await GitHubLinks.GetClosingIssuesAsync(api, WorkspacePath, pull.Number, cancellationToken).ConfigureAwait(false);
        var issues = await Task.WhenAll(links.Select(link => api.FindAsync<IssueDto>(
            $"repos/{link.Repository.NameWithOwner}/issues/{link.Number}", cancellationToken))).ConfigureAwait(false);
        foreach (var issue in issues.OfType<IssueDto>())
            yield return new GitHubWorkItem(api, issue);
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
