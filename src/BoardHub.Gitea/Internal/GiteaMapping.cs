using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.Gitea.Internal;

internal static class GiteaMapping
{
    /// <summary>Gitea attributes the contributions of deleted accounts to "Ghost" itself, so this is only a precaution.</summary>
    public static string Author(UserDto? user) => user?.Login ?? "Ghost";

    public static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    public static IReadOnlyList<string> Labels(List<NamedDto>? labels) => [.. (labels ?? []).Select(label => label.Name)];

    public static IComment Comment(DateTimeOffset timestamp, UserDto? user, string? body) =>
        new Comment(timestamp.UtcDateTime, Author(user), body ?? string.Empty);

    public static IDiscussion Discussion(CommentDto comment) => new Discussion([Comment(comment.CreatedAt, comment.User, comment.Body)]);

    /// <summary>Groups the comments of all reviews of a pull request into threads.</summary>
    public static IEnumerable<IDiscussion> Threads(IEnumerable<ReviewCommentDto> comments) =>
        comments.GroupBy(GetThread).Select(thread =>
        {
            var ordered = thread.OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id).ToList();
            var first = ordered[0];
            return new Discussion(
                [.. ordered.Select(comment => Comment(comment.CreatedAt, comment.User, comment.Body))],
                ordered.Any(comment => comment.Resolver is not null),
                first.Path,
                first.Line ?? first.OriginalLine ?? Line(first.Position) ?? Line(first.OriginalPosition));
        });

    // Newer versions of Gitea can have several threads on a line. For others, all comments on a line are one thread.
    private static (long? Id, string? Path, int Position, int OriginalPosition) GetThread(ReviewCommentDto comment) =>
        comment.OriginalLine is null
            ? (null, comment.Path, comment.Position, comment.OriginalPosition)
            : (comment.InReplyToId ?? comment.Id, null, 0, 0);

    private static int? Line(int position) => position > 0 ? position : null;
}
