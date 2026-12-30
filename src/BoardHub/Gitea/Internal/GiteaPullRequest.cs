using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.Gitea.Internal;

internal sealed class GiteaPullRequest(WebApiClient api, RepositoryDto repository, PullRequestDto pull) : IPullRequest
{
    public string Id { get; } = pull.Number.ToString(CultureInfo.InvariantCulture);

    public string WorkspacePath => repository.FullName;

    public string Title => pull.Title;

    public string? Description => GiteaMapping.NullIfEmpty(pull.Body);

    public string Author => GiteaMapping.Author(pull.User);

    public IReadOnlyList<string> Labels { get; } = GiteaMapping.Labels(pull.Labels);

    public DateTime CreatedAt => pull.CreatedAt.UtcDateTime;

    public DateTime? ClosedAt => (pull.MergedAt ?? pull.ClosedAt)?.UtcDateTime;

    public Uri Url { get; } = new(pull.HtmlUrl);

    public PullRequestState State => pull switch
    {
        { Merged: true } => PullRequestState.Merged,
        { State: "closed" } => PullRequestState.Closed,
        _ => PullRequestState.Open,
    };

    public bool IsDraft => pull.Draft;

    public string Repository => repository.Name;

    public string SourceBranch { get; } =
        pull.Head.Ref.StartsWith("refs/pull/", StringComparison.Ordinal) && pull.Head.Label is { Length: > 0 } label
            ? label
            : pull.Head.Ref;

    public string TargetBranch => pull.Base.Ref;

    public string? MergeCommitHash => pull.Merged ? GiteaMapping.NullIfEmpty(pull.MergeCommitSha) : null;

    private string CommentsPath => $"repos/{WorkspacePath}/issues/{Id}/comments";

    public async IAsyncEnumerable<IWorkItem> GetWorkItemsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Merging also closes the issues that the comments on the pull request refer to with a keyword.
        var comments = await api.GetAsync<List<CommentDto>>(CommentsPath, cancellationToken).ConfigureAwait(false);
        var references = GiteaLinks.FindClosingReferences(pull.Title, repository)
            .Concat(comments
                .Select(comment => comment.Body)
                .Prepend(pull.Body)
                .SelectMany(text => GiteaLinks.FindClosingReferencesInMarkdown(text, repository)));
        foreach (var issue in await GiteaLinks.GetIssuesAsync(api, references, cancellationToken).ConfigureAwait(false))
            yield return new GiteaWorkItem(api, issue);
    }

    /// <summary>The conversation consists of plain comments, and reviews with a summary and comments on lines.</summary>
    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var reviewsPath = $"repos/{WorkspacePath}/pulls/{Id}/reviews";
        var comments = api.GetAsync<List<CommentDto>>(CommentsPath, cancellationToken);
        var allReviews = api.GetAllNumberedPagesAsync<ReviewDto>(reviewsPath, cancellationToken);
        await Task.WhenAll(comments, allReviews).ConfigureAwait(false);

        // Users can see their own reviews before they submit them.
        var reviews = (await allReviews.ConfigureAwait(false)).Where(review => review.State != "PENDING").ToList();
        var reviewComments = await Task.WhenAll(reviews
            .Where(review => review.CommentsCount > 0)
            .Select(review => api.GetAsync<List<ReviewCommentDto>>($"{reviewsPath}/{review.Id}/comments", cancellationToken))).ConfigureAwait(false);

        var discussions = (await comments.ConfigureAwait(false)).Select(GiteaMapping.Discussion)
            .Concat(reviews
                .Where(review => !string.IsNullOrEmpty(review.Body))
                .Select(review => new Discussion([GiteaMapping.Comment(review.SubmittedAt, review.User, review.Body)])))
            .Concat(GiteaMapping.Threads(reviewComments.SelectMany(items => items)));
        foreach (var discussion in discussions.OrderBy(discussion => discussion.Comments[0].Timestamp))
            yield return discussion;
    }
}
