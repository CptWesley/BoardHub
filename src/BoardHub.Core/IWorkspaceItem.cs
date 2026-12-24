namespace BoardHub.Core;

/// <summary>What work items and pull requests have in common. All timestamps are in UTC.</summary>
public interface IWorkspaceItem
{
    /// <summary>The identifier of the item, unique per type of item within its workspace.</summary>
    public string Id { get; }

    /// <summary>The path of the workspace the item lives in. Related items can live in different workspaces.</summary>
    public string WorkspacePath { get; }

    public string Title { get; }

    /// <summary>The description as stored by the vendor: Markdown or HTML.</summary>
    public string? Description { get; }

    public string Author { get; }

    public IReadOnlyList<string> Labels { get; }

    public DateTime CreatedAt { get; }

    public DateTime? ClosedAt { get; }

    /// <summary>The address of the item in the vendor's web interface.</summary>
    public Uri Url { get; }

    /// <summary>Streams the comment threads on this item, oldest first.</summary>
    public IAsyncEnumerable<IDiscussion> GetDiscussionsAsync(CancellationToken cancellationToken = default);
}
