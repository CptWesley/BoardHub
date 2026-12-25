using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Runtime.CompilerServices;

namespace BoardHub.GitLab;

/// <summary>An issue, task, incident or any other type of work item of a project, or an epic of a group.</summary>
internal sealed class GitLabWorkItem(GitLabClient client, WorkItemDto item) : IWorkItem
{
    public string Id => item.Iid;

    // Related items can live in other projects, and epics live in groups, so this can't come from the workspace.
    public string WorkspacePath { get; } = item.Namespace?.FullPath ?? GitLabAddress.GetWorkspacePath(new Uri(item.WebUrl), client.Root);

    public string Title => item.Title;

    public string? Description => item.Description;

    public string Author => GitLabMapping.Author(item.Author);

    public IReadOnlyList<string> Labels { get; } =
        [.. (item.Features?.Labels?.Labels?.Nodes ?? []).OfType<TitleDto>().Select(label => label.Title)];

    public DateTime CreatedAt => item.CreatedAt.UtcDateTime;

    public DateTime UpdatedAt => item.UpdatedAt.UtcDateTime;

    public DateTime? ClosedAt => item.ClosedAt?.UtcDateTime;

    public Uri Url { get; } = new(item.WebUrl);

    public WorkItemKind Kind => item.WorkItemType is null ? WorkItemKind.Issue : Parsing.Kind(item.WorkItemType.Name);

    public string? KindName => item.WorkItemType?.Name;

    public WorkItemState State => item.State == "CLOSED" ? WorkItemState.Closed : WorkItemState.Open;

    // The custom statuses of paid tiers are not used, as asking for them fails on instances with the Community Edition.
    public string StateName => item.State.ToLowerInvariant();

    public string? StateReason => null;

    public string? Priority => null;

    public string? Iteration => item.Features?.Milestone?.Milestone?.Title;

    public IReadOnlyList<string> Areas => [];

    public IReadOnlyList<string> Assignees { get; } =
        [.. (item.Features?.Assignees?.Assignees?.Nodes ?? []).OfType<UserDto>().Select(user => user.Username)];

    public async Task<IWorkItem?> GetParentAsync(CancellationToken cancellationToken = default)
    {
        var parent = await client.QueryWorkItemAsync(
            WorkspacePath,
            Id,
            $$"""features { hierarchy { parent { {{GitLabClient.WorkItemFields}} } } }""",
            found => found.Features?.Hierarchy?.Parent,
            cancellationToken).ConfigureAwait(false);
        return parent is null ? null : new GitLabWorkItem(client, parent);
    }

    public async IAsyncEnumerable<IWorkItem> GetChildrenAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var children = client.QueryWorkItemPagesAsync(
            WorkspacePath,
            Id,
            $$"""
            hierarchy { children(first: 100, after: $after) { {{GitLabClient.PageInfo}} nodes { {{GitLabClient.WorkItemFields}} } } }
            """,
            features => features.Hierarchy?.Children,
            cancellationToken);
        await foreach (var child in children.ConfigureAwait(false))
            yield return new GitLabWorkItem(client, child);
    }

    public async IAsyncEnumerable<IWorkItem> GetRelatedWorkItemsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = client.QueryWorkItemPagesAsync(
            WorkspacePath,
            Id,
            $$"""
            linkedItems {
              linkedItems(first: 100, after: $after) { {{GitLabClient.PageInfo}} nodes { workItem { {{GitLabClient.WorkItemFields}} } } }
            }
            """,
            features => features.LinkedItems?.LinkedItems,
            cancellationToken);
        await foreach (var link in links.ConfigureAwait(false))
        {
            if (link.WorkItem is not null)
                yield return new GitLabWorkItem(client, link.WorkItem);
        }
    }

    public async IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var links = client.QueryWorkItemPagesAsync(
            WorkspacePath,
            Id,
            $$"""
            development {
              closingMergeRequests(first: 100, after: $after) {
                {{GitLabClient.PageInfo}} nodes { mergeRequest { iid project { fullPath } } }
              }
            }
            """,
            features => features.Development?.ClosingMergeRequests,
            cancellationToken);

        var requests = new List<Task<IPullRequest?>>();
        await foreach (var link in links.ConfigureAwait(false))
        {
            if (link.MergeRequest is { Project: { } project } pull)
                requests.Add(client.FindPullRequestAsync(project.FullPath, pull.Iid, cancellationToken));
        }

        var pulls = await Task.WhenAll(requests).ConfigureAwait(false);
        foreach (var pull in pulls.OfType<IPullRequest>().OrderByDescending(pull => pull.CreatedAt))
            yield return pull;
    }

    public async IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var discussions = client.QueryWorkItemPagesAsync(
            WorkspacePath,
            Id,
            $$"""notes { {{GitLabClient.Discussions}} }""",
            features => features.Notes?.Discussions,
            cancellationToken);
        await foreach (var discussion in discussions.ConfigureAwait(false))
        {
            if (GitLabMapping.Discussion(discussion) is { } converted)
                yield return converted;
        }
    }
}
