namespace BoardHub.Core;

/// <summary>A thread of one or more comments.</summary>
public interface IDiscussion
{
    /// <summary>The comments, oldest first. Never empty.</summary>
    public IReadOnlyList<IComment> Comments { get; }

    /// <summary>Whether the thread is resolved, or null when the vendor does not tell.</summary>
    public bool? IsResolved { get; }

    /// <summary>The file the thread is about, relative to the repository root, or null for a general thread.</summary>
    public string? FilePath { get; }

    /// <summary>The 1-based line in <see cref="FilePath"/> the thread is about, if any.</summary>
    public int? Line { get; }
}
