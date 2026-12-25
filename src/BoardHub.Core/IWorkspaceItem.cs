namespace BoardHub.Core;

/// <summary>What work items and pull requests have in common. All timestamps are in UTC.</summary>
public interface IWorkspaceItem
{
    /// <summary>The identifier of the item, unique per type of item within its workspace.</summary>
    public string Id { get; }

    /// <summary>
    /// The path of the workspace the item lives in. Related items can live in different workspaces. On Azure DevOps, this is
    /// always the project, also for items from the workspace of a repository. On GitLab, this is a group for epics, which can't
    /// be opened as a workspace.
    /// </summary>
    public string WorkspacePath { get; }

    /// <summary>The title of the item.</summary>
    public string Title { get; }

    /// <summary>
    /// The description as stored by the vendor: Markdown or HTML. Azure DevOps has separate fields for the reproduction steps
    /// and acceptance criteria of a work item; these follow the description, each below an HTML heading.
    /// </summary>
    public string? Description { get; }

    /// <summary>Who created the item: a login on GitHub and GitLab, a display name on Azure DevOps.</summary>
    public string Author { get; }

    /// <summary>The names of the labels on the item; Azure DevOps calls these tags on work items.</summary>
    public IReadOnlyList<string> Labels { get; }

    /// <summary>When the item was created.</summary>
    public DateTime CreatedAt { get; }

    /// <summary>When the item was closed or merged, or null when the vendor has no such date, as for open items.</summary>
    public DateTime? ClosedAt { get; }

    /// <summary>The address of the item in the vendor's web interface.</summary>
    public Uri Url { get; }

    /// <summary>Streams the comment threads on this item, oldest first.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The comment threads, requested while enumerating.</returns>
    public IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(CancellationToken cancellationToken = default);
}
