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

    /// <summary>Whether this belongs to a group instead of a project, as epics do.</summary>
    private bool IsInGroup => item.WebUrl.StartsWith($"{client.Root.AbsoluteUri}groups/", StringComparison.Ordinal);

    public async IAsyncEnumerable<LinkedWorkItem> GetLinkedWorkItemsAsync(
        WorkItemRelationships filter = WorkItemRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        const WorkItemRelationships fromLinks =
            WorkItemRelationships.Blocker | WorkItemRelationships.Blocked | WorkItemRelationships.Related;
        const WorkItemRelationships fromNotes =
            WorkItemRelationships.Mentioning | WorkItemRelationships.Mentioned
            | WorkItemRelationships.Duplicate | WorkItemRelationships.Original
            | WorkItemRelationships.MoveSource | WorkItemRelationships.MoveTarget
            | WorkItemRelationships.CloneSource | WorkItemRelationships.CloneTarget;
        var links = new LinkCollector<IWorkItem, WorkItemRelationships>(filter, this);
        var parent = links.Wants(WorkItemRelationships.Parent) ? FindParentAsync(cancellationToken) : Task.FromResult<WorkItemDto?>(null);
        var children = links.Wants(WorkItemRelationships.Child) ? GetChildrenAsync(cancellationToken) : Task.FromResult<List<WorkItemDto>>([]);
        var linkedItems = links.Wants(fromLinks) ? GetLinkedItemsAsync(cancellationToken) : Task.FromResult<List<LinkedItemDto>>([]);
        var notes = links.Wants(fromNotes) ? GetNotesAsync(cancellationToken) : Task.FromResult<List<NoteDto>>([]);
        await Task.WhenAll(parent, children, linkedItems, notes).ConfigureAwait(false);

        if (await parent.ConfigureAwait(false) is { } found)
            links.Add(WorkItemRelationships.Parent, new GitLabWorkItem(client, found));
        foreach (var child in await children.ConfigureAwait(false))
            links.Add(WorkItemRelationships.Child, new GitLabWorkItem(client, child));

        foreach (var link in await linkedItems.ConfigureAwait(false))
        {
            var relationship = link.LinkType switch
            {
                "is_blocked_by" => WorkItemRelationships.Blocker,
                "blocks" => WorkItemRelationships.Blocked,
                _ => WorkItemRelationships.Related,
            };
            if (link.WorkItem is not null)
                links.Add(relationship, new GitLabWorkItem(client, link.WorkItem));
        }

        await AddNotesAsync(links, await notes.ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

        var linked = await links.ResolveAsync(FindAsync).ConfigureAwait(false);
        foreach (var (other, relationships) in linked)
            yield return new LinkedWorkItem(other, relationships);

        Task<IWorkItem?> FindAsync(string path, string id) => client.FindWorkItemAsync(path, id, cancellationToken);
    }

    public async IAsyncEnumerable<LinkedPullRequest> GetPullRequestsAsync(
        PullRequestRelationships filter = PullRequestRelationships.All,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        const string reference = "iid project { fullPath }";
        var links = new LinkCollector<IPullRequest, PullRequestRelationships>(filter);
        if (links.Wants(PullRequestRelationships.Closes))
        {
            var closing = QueryDevelopmentAsync(
                "closingMergeRequests", $"mergeRequest {{ {reference} }}", development => development.ClosingMergeRequests, cancellationToken);
            await foreach (var link in closing.ConfigureAwait(false))
                AddPull(PullRequestRelationships.Closes, link.MergeRequest);
        }

        if (links.Wants(PullRequestRelationships.Mentions))
        {
            var related = QueryDevelopmentAsync(
                "relatedMergeRequests", reference, development => development.RelatedMergeRequests, cancellationToken);
            await foreach (var pull in related.ConfigureAwait(false))
                AddPull(PullRequestRelationships.Mentions, pull);
        }

        if (links.Wants(PullRequestRelationships.MentionedBy))
        {
            foreach (var (path, id, isPullRequest) in FindMentions(await GetNotesAsync(cancellationToken).ConfigureAwait(false)))
            {
                if (isPullRequest)
                    links.Add(PullRequestRelationships.MentionedBy, path, id);
            }
        }

        var linked = await links.ResolveAsync(
            (path, id) => client.FindPullRequestAsync(path, id, cancellationToken)).ConfigureAwait(false);
        foreach (var (pull, relationships) in linked.OrderByDescending(link => link.Item.CreatedAt))
            yield return new LinkedPullRequest(pull, relationships);

        void AddPull(PullRequestRelationships relationship, MergeRequestReferenceDto? pull)
        {
            if (pull is { Project: { } project })
                links.Add(relationship, project.FullPath, pull.Iid);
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

    /// <summary>Adds what the notes tell, both those that users wrote and those in which GitLab records changes.</summary>
    private async Task AddNotesAsync(
        LinkCollector<IWorkItem, WorkItemRelationships> links, List<NoteDto> notes, CancellationToken cancellationToken)
    {
        foreach (var text in notes.Where(note => note.System).Select(note => note.Body))
        {
            var relationship = GitLabLinks.GetRelationship(text);
            if (!links.Wants(relationship))
                continue;

            foreach (var (path, id, _) in FindReferences(text).Where(reference => !reference.IsPullRequest))
            {
                // Duplicates are closed. Opening one again undoes that, without a note that tells so.
                if (relationship == WorkItemRelationships.Duplicate)
                {
                    var duplicate = await client.FindWorkItemAsync(path, id, cancellationToken).ConfigureAwait(false);
                    if (duplicate is { State: WorkItemState.Closed })
                        links.Add(relationship, duplicate);
                }
                else if (relationship != WorkItemRelationships.Original || State == WorkItemState.Closed)
                {
                    links.Add(relationship, path, id);
                }
            }
        }

        if (links.Wants(WorkItemRelationships.Mentioned))
        {
            foreach (var (path, id, _) in FindMentions(notes).Where(reference => !reference.IsPullRequest))
                links.Add(WorkItemRelationships.Mentioned, path, id);
        }
    }

    /// <summary>Finds what the description and comments mention.</summary>
    private IEnumerable<(string WorkspacePath, string Id, bool IsPullRequest)> FindMentions(IEnumerable<NoteDto> notes) =>
        notes
            .Where(note => !note.System)
            .Select(note => note.Body)
            .Prepend(item.Description)
            .SelectMany(text => FindReferences(Markdown.RemoveCode(text)));

    private IEnumerable<(string WorkspacePath, string Id, bool IsPullRequest)> FindReferences(string text) =>
        GitLabLinks.FindReferences(text, WorkspacePath, IsInGroup, client.Root);

    private Task<WorkItemDto?> FindParentAsync(CancellationToken cancellationToken) => client.QueryWorkItemAsync(
        WorkspacePath,
        Id,
        $$"""features { hierarchy { parent { {{GitLabClient.WorkItemFields}} } } }""",
        found => found.Features?.Hierarchy?.Parent,
        cancellationToken);

    private Task<List<WorkItemDto>> GetChildrenAsync(CancellationToken cancellationToken) => ToListAsync(client.QueryWorkItemPagesAsync(
        WorkspacePath,
        Id,
        $$"""
        hierarchy { children(first: 100, after: $after) { {{GitLabClient.PageInfo}} nodes { {{GitLabClient.WorkItemFields}} } } }
        """,
        features => features.Hierarchy?.Children,
        cancellationToken));

    private Task<List<LinkedItemDto>> GetLinkedItemsAsync(CancellationToken cancellationToken) => ToListAsync(client.QueryWorkItemPagesAsync(
        WorkspacePath,
        Id,
        $$"""
        linkedItems {
          linkedItems(first: 100, after: $after) { {{GitLabClient.PageInfo}} nodes { linkType workItem { {{GitLabClient.WorkItemFields}} } } }
        }
        """,
        features => features.LinkedItems?.LinkedItems,
        cancellationToken));

    private IAsyncEnumerable<T> QueryDevelopmentAsync<T>(
        string list, string selection, Func<DevelopmentFeatureDto, ConnectionDto<T>?> getPage, CancellationToken cancellationToken)
        where T : class =>
        client.QueryWorkItemPagesAsync(
            WorkspacePath,
            Id,
            $$"""development { {{list}}(first: 100, after: $after) { {{GitLabClient.PageInfo}} nodes { {{selection}} } } }""",
            features => features.Development is { } development ? getPage(development) : null,
            cancellationToken);

    private async Task<List<NoteDto>> GetNotesAsync(CancellationToken cancellationToken) =>
        GitLabMapping.Notes(await ToListAsync(QueryDiscussionsAsync(cancellationToken)).ConfigureAwait(false));

    private IAsyncEnumerable<DiscussionDto> QueryDiscussionsAsync(CancellationToken cancellationToken) => client.QueryWorkItemPagesAsync(
        WorkspacePath,
        Id,
        $$"""notes { {{GitLabClient.Discussions}} }""",
        features => features.Notes?.Discussions,
        cancellationToken);

    private static async Task<List<T>> ToListAsync<T>(IAsyncEnumerable<T> source)
    {
        var items = new List<T>();
        await foreach (var item in source.ConfigureAwait(false))
            items.Add(item);
        return items;
    }
}
