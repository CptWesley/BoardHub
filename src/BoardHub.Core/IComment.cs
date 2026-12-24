namespace BoardHub.Core;

public interface IComment
{
    public DateTime Timestamp { get; }

    public string Author { get; }

    public string Content { get; }
}
