using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.GitHub;

internal static class GitHubMapping
{
    /// <summary>GitHub attributes the contributions of deleted accounts to "ghost".</summary>
    public static string Author(UserDto? user) => user?.Login ?? "ghost";

    public static IComment Comment(DateTime timestamp, UserDto? user, string? body) => new Comment(timestamp, Author(user), body ?? string.Empty);

    public static IDiscussion Discussion(CommentDto comment) =>
        new Discussion([Comment(comment.CreatedAt, comment.User, comment.Body)]);
}
