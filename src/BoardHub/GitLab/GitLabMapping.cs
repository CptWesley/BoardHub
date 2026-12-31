using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.GitLab;

internal static class GitLabMapping
{
    /// <summary>GitLab attributes the contributions of deleted accounts to "ghost".</summary>
    public static string Author(UserDto? user) => user?.Username ?? "ghost";

    /// <summary>Gets everything in the discussions, including the notes in which GitLab records changes.</summary>
    public static List<NoteDto> Notes(IEnumerable<DiscussionDto> discussions) =>
        [.. discussions.SelectMany(discussion => discussion.Notes?.Nodes ?? []).OfType<NoteDto>()];

    /// <summary>Converts a discussion, or returns null when it only records changes, such as an added label.</summary>
    public static IDiscussion? Discussion(DiscussionDto discussion)
    {
        var notes = (discussion.Notes?.Nodes ?? []).OfType<NoteDto>().Where(note => !note.System).ToList();
        if (notes.Count == 0)
            return null;

        var position = notes[0].Position;
        return new Discussion(
            [.. notes.Select(note => new Comment(note.CreatedAt.UtcDateTime, Author(note.Author), note.Body))],
            discussion.Resolvable ? discussion.Resolved : null,
            position?.FilePath,
            position?.NewLine ?? position?.OldLine);
    }
}
