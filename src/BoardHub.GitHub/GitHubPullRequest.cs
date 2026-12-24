using System.Globalization;
using BoardHub.Core;
using BoardHub.Core.Internal;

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

    public PullRequestState State =>
        pull.MergedAt is not null ? PullRequestState.Merged
        : pull.State == "closed" ? PullRequestState.Closed
        : PullRequestState.Open;

    public bool IsDraft => pull.Draft;

    public string Repository => repository.Name;

    public string SourceBranch => pull.Head.Ref;

    public string TargetBranch => pull.Base.Ref;

    /// <summary>The REST API does not expose which issues are linked, so ask GraphQL for those and REST for their contents.</summary>
    public async Task<IReadOnlyList<IWorkItem>> GetWorkItemsAsync(CancellationToken cancellationToken = default)
    {
        // 100 is the most GitHub returns per page; no realistic pull request closes more issues than that.
        const string query = """
            query($owner: String!, $name: String!, $number: Int!) {
              repository(owner: $owner, name: $name) {
                pullRequest(number: $number) {
                  closingIssuesReferences(first: 100) { nodes { number repository { nameWithOwner } } }
                }
              }
            }
            """;
        var (owner, name) = Parsing.WorkspacePath(WorkspacePath, "owner/repository");
        var response = await api.PostAsync<LinkedIssuesResponseDto>(
            "graphql", new { query, variables = new { owner, name, number = pull.Number } }, cancellationToken).ConfigureAwait(false);

        // GraphQL reports failures in a successful response. Issues that can't be read are null, next to an error for each.
        var links = response.Data?.Repository?.PullRequest?.ClosingIssuesReferences?.Nodes
            ?? throw new PlatformException(
                $"GitHub did not return the linked issues: {response.Errors?.FirstOrDefault()?.Message ?? "no details"}");

        var issues = await Task.WhenAll(links.OfType<LinkedIssueDto>().Select(link => api.FindAsync<IssueDto>(
            $"repos/{link.Repository.NameWithOwner}/issues/{link.Number}", cancellationToken))).ConfigureAwait(false);
        return [.. issues.OfType<IssueDto>().Select(issue => new GitHubWorkItem(api, issue))];
    }

    /// <summary>GitHub spreads the conversation over three resources: plain comments, review summaries and review threads.</summary>
    public async Task<IReadOnlyList<IDiscussion>> GetDiscussionsAsync(CancellationToken cancellationToken = default)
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

        return [.. discussions.OrderBy(discussion => discussion.Comments[0].Timestamp)];
    }
}
