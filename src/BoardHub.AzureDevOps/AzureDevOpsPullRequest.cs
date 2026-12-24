using System.Globalization;
using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.AzureDevOps;

internal sealed class AzureDevOpsPullRequest(AzureDevOpsOrganization organization, ProjectDto project, PullRequestDto pull) : IPullRequest
{
    private const string BranchPrefix = "refs/heads/";

    public string Id { get; } = pull.PullRequestId.ToString(CultureInfo.InvariantCulture);

    public string WorkspacePath => $"{organization.Name}/{project.Name}";

    public string Title => pull.Title;

    public string? Description => pull.Description;

    public string Author => pull.CreatedBy?.DisplayName ?? "";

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

    public async Task<IReadOnlyList<IWorkItem>> GetWorkItemsAsync(CancellationToken cancellationToken = default)
    {
        var references = await organization.Api.GetAsync<ListDto<ResourceReferenceDto>>(
            $"{organization.UrlPath(project.Name)}/_apis/git/repositories/{pull.Repository.Id}/pullRequests/{Id}/workitems?api-version=7.1",
            cancellationToken).ConfigureAwait(false);
        return await organization.GetWorkItemsAsync(
            [.. references.Value.Select(reference => int.Parse(reference.Id, CultureInfo.InvariantCulture))],
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<IDiscussion>> GetDiscussionsAsync(CancellationToken cancellationToken = default)
    {
        var threads = await organization.Api.GetAsync<ListDto<ThreadDto>>(
            $"{organization.UrlPath(project.Name)}/_apis/git/repositories/{pull.Repository.Id}/pullRequests/{Id}/threads?api-version=7.1",
            cancellationToken).ConfigureAwait(false);

        var discussions = new List<IDiscussion>();
        foreach (var thread in threads.Value.Where(thread => !thread.IsDeleted))
        {
            // Azure DevOps also logs events, such as votes and pushes, as "system" comments.
            var comments = thread.Comments
                .Where(comment => !comment.IsDeleted && comment.CommentType != "system")
                .OrderBy(comment => comment.PublishedDate)
                .Select(comment => new Comment(comment.PublishedDate, comment.Author?.DisplayName ?? "", comment.Content ?? ""))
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

        return [.. discussions.OrderBy(discussion => discussion.Comments[0].Timestamp)];
    }

    private static bool? IsResolved(string? status) => status switch
    {
        "active" or "pending" => false,
        "fixed" or "wontFix" or "closed" or "byDesign" => true,
        _ => null,
    };

    private static string BranchName(string refName) =>
        refName.StartsWith(BranchPrefix, StringComparison.Ordinal) ? refName.Substring(BranchPrefix.Length) : refName;
}
