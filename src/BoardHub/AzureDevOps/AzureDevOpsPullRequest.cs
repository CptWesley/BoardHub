using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.AzureDevOps;

internal sealed class AzureDevOpsPullRequest(AzureDevOpsOrganization organization, ProjectDto project, PullRequestDto pull) : IPullRequest
{
    /// <summary>What precedes the name of a branch in the name of its ref.</summary>
    public const string BranchPrefix = "refs/heads/";

    public string Id { get; } = pull.PullRequestId.ToString(CultureInfo.InvariantCulture);

    public string WorkspacePath => $"{organization.Name}/{project.Name}";

    public string Title => pull.Title;

    public string? Description => pull.Description;

    public string Author => pull.CreatedBy?.DisplayName ?? string.Empty;

    public IReadOnlyList<string> Labels { get; } = [.. (pull.Labels ?? []).Select(label => label.Name)];

    public DateTime CreatedAt => pull.CreationDate;

    public DateTime? ClosedAt => pull.ClosedDate;

    public Uri Url { get; } = organization.WebUrl(
        project.Name, $"/_git/{Uri.EscapeDataString(pull.Repository.Name)}/pullrequest/{pull.PullRequestId}");

    public PullRequestState State => pull.Status switch
    {
        "completed" => PullRequestState.Merged,
        "abandoned" => PullRequestState.Closed,
        _ => PullRequestState.Open,
    };

    public bool IsDraft => pull.IsDraft;

    public string Repository => pull.Repository.Name;

    public string SourceBranch => BranchName(pull.SourceRefName);

    public string TargetBranch => BranchName(pull.TargetRefName);

    public string? MergeCommitHash => State == PullRequestState.Merged ? pull.LastMergeCommit?.CommitId : null;

    public async IAsyncEnumerable<PullRequestWorkItem> GetWorkItemsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var references = new List<(int Id, PullRequestRelationships Relationship)>();
        if ((filter & PullRequestRelationships.Linked) != 0)
        {
            var linked = await organization.Api.GetAsync<ListDto<ResourceReferenceDto>>(
                $"{organization.UrlPath(project.Name)}/_apis/git/repositories/{pull.Repository.Id}/pullRequests/{Id}/workitems?api-version=7.1",
                cancellationToken).ConfigureAwait(false);
            references.AddRange(linked.Value.Select(reference => (
                int.Parse(reference.Id, CultureInfo.InvariantCulture), PullRequestRelationships.Linked)));
        }

        if ((filter & PullRequestRelationships.Mentions) != 0)
        {
            var threads = await GetThreadsAsync(cancellationToken).ConfigureAwait(false);
            references.AddRange(threads
                .SelectMany(GetComments)
                .Select(comment => comment.Content)
                .Prepend(pull.Description)
                .SelectMany(text => AzureDevOpsLinks.FindReferences(text, organization.Address))
                .Where(mention => !mention.IsPullRequest)
                .Select(mention => (mention.Id, PullRequestRelationships.Mentions)));
        }

        var links = references.ToLookup(link => link.Id.ToString(CultureInfo.InvariantCulture), link => link.Relationship);
        var items = organization.GetWorkItemsAsync(
            [.. references.Select(link => link.Id).Distinct()], project.Name, cancellationToken);
        await foreach (var item in items.ConfigureAwait(false))
            yield return new PullRequestWorkItem(item, links[item.Id].Aggregate((all, relationship) => all | relationship));
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var discussions = new List<IDiscussion>();
        foreach (var thread in await GetThreadsAsync(cancellationToken).ConfigureAwait(false))
        {
            var comments = GetComments(thread)
                .OrderBy(comment => comment.PublishedDate)
                .Select(comment => new Comment(comment.PublishedDate, comment.Author?.DisplayName ?? string.Empty, comment.Content ?? string.Empty))
                .ToList();
            if (comments.Count == 0)
                continue;

            var context = thread.ThreadContext;
            discussions.Add(new Discussion(
                comments,
                IsResolved(thread.Status),
                context?.FilePath?.TrimStart('/'),
                (context?.RightFileStart ?? context?.LeftFileStart)?.Line));
        }

        foreach (var discussion in discussions.OrderBy(discussion => discussion.Comments[0].Timestamp))
            yield return discussion;
    }

    private async Task<IEnumerable<ThreadDto>> GetThreadsAsync(CancellationToken cancellationToken)
    {
        var threads = await organization.Api.GetAsync<ListDto<ThreadDto>>(
            $"{organization.UrlPath(project.Name)}/_apis/git/repositories/{pull.Repository.Id}/pullRequests/{Id}/threads?api-version=7.1",
            cancellationToken).ConfigureAwait(false);
        return threads.Value.Where(thread => !thread.IsDeleted);
    }

    // Azure DevOps also logs events, such as votes and pushes, as "system" comments.
    private static IEnumerable<ThreadCommentDto> GetComments(ThreadDto thread) =>
        thread.Comments.Where(comment => !comment.IsDeleted && comment.CommentType != "system");

    private static bool? IsResolved(string? status) => status switch
    {
        "active" or "pending" => false,
        "fixed" or "wontFix" or "closed" or "byDesign" => true,
        _ => null,
    };

    private static string BranchName(string refName) =>
        refName.StartsWith(BranchPrefix, StringComparison.Ordinal) ? refName.Substring(BranchPrefix.Length) : refName;
}
