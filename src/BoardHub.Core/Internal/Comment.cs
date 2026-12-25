namespace BoardHub.Core.Internal;

internal sealed class Comment(DateTime timestamp, string author, string content) : IComment
{
    public DateTime Timestamp { get; } = timestamp;

    public string Author { get; } = author;

    public string Content { get; } = content;
}
