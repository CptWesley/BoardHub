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

    public async IAsyncEnumerable<PullRequestWorkItem> GetWorkItemsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        const PullRequestRelationships fromTexts =
            PullRequestRelationships.Closes | PullRequestRelationships.Reopens | PullRequestRelationships.Mentions;
        var links = new LinkCollector<IWorkItem, PullRequestRelationships>(filter);
        if (links.Wants(fromTexts))
        {
            // Merging also closes the issues that the comments on the pull request refer to with a keyword.
            var comments = await api.GetAsync<List<CommentDto>>(CommentsPath, cancellationToken).ConfigureAwait(false);
            var references = GiteaLinks.FindReferences(pull.Title, WorkspacePath, repository.HtmlUrl)
                .Concat(comments
                    .Select(comment => comment.Body)
                    .Prepend(pull.Body)
                    .SelectMany(text => GiteaLinks.FindReferencesInMarkdown(text, WorkspacePath, repository.HtmlUrl)));
            foreach (var (path, number, relationships) in references)
                links.Add(relationships, path, number.ToString(CultureInfo.InvariantCulture));
        }

        if (links.Wants(PullRequestRelationships.MentionedBy))
        {
            var events = await GiteaLinks.GetTimelineAsync(api, WorkspacePath, Id, cancellationToken).ConfigureAwait(false);
            AddIssues(PullRequestRelationships.MentionedBy, events.Select(item => item.RefIssue).OfType<IssueDto>());
        }

        if (links.Wants(PullRequestRelationships.Blocks))
        {
            AddIssues(
                PullRequestRelationships.Blocks,
                await GiteaLinks.GetDependenciesAsync(api, WorkspacePath, Id, "blocks", cancellationToken).ConfigureAwait(false));
        }

        if (links.Wants(PullRequestRelationships.BlockedBy))
        {
            AddIssues(
                PullRequestRelationships.BlockedBy,
                await GiteaLinks.GetDependenciesAsync(api, WorkspacePath, Id, "dependencies", cancellationToken).ConfigureAwait(false));
        }

        var linked = await links.ResolveAsync(
            (path, id) => GiteaLinks.FindWorkItemAsync(api, path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (item, relationships) in linked)
            yield return new PullRequestWorkItem(item, relationships);

        void AddIssues(PullRequestRelationships relationship, IEnumerable<IssueDto> issues)
        {
            foreach (var other in issues.Where(other => other is { Repository: not null, PullRequest: null }))
                links.Add(relationship, new GiteaWorkItem(api, other));
        }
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
