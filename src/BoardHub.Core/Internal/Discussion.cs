namespace BoardHub.Core.Internal;

internal sealed class Discussion(
    IReadOnlyList<IComment> comments,
    bool? isResolved = null,
    string? filePath = null,
    int? line = null) : IDiscussion
{
    public IReadOnlyList<IComment> Comments { get; } = comments;

    public bool? IsResolved { get; } = isResolved;

    public string? FilePath { get; } = filePath;

    public int? Line { get; } = line;
}
