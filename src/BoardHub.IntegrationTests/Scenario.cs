namespace BoardHub.IntegrationTests;

/// <summary>
/// What <see cref="SelfHostedServer.SeedAsync"/> creates on every server. The constants are the same for all vendors; the
/// properties are what the server came up with.
/// </summary>
public sealed record Scenario
{
    public const string ProjectName = "project";
    public const string ProjectDescription = "Seeded by the integration tests";

    /// <summary>An open item with a description, label, milestone, comment and the user as its assignee.</summary>
    public const string OpenItemTitle = "Login page is slow";
    public const string OpenItemDescription = "The session hits a timeout.";
    public const string Label = "urgent";
    public const string Milestone = "v1";
    public const string ItemComment = "Same here";

    /// <summary>Has words from both the title and description of the open item, in another order.</summary>
    public const string OpenItemSearch = "timeout login";

    /// <summary>A closed item without anything else.</summary>
    public const string ClosedItemTitle = "Typo on the home page";

    /// <summary>Open items that only exist to need more than one page, for which vendors allow at most 100 items.</summary>
    public const string FillerTitle = "Filler";
    public const int FillerCount = 101;

    /// <summary>
    /// An open draft with the label, that closes the open item. Its branch has one commit, which adds the file and whose
    /// message closes the open item too. It has a resolved thread of a single comment on a line of the file.
    /// </summary>
    public const string OpenPullTitle = "Speed up the login page";
    public const string OpenPullBranch = "feature/login";
    public const string FileName = "login.txt";
    public const string FileContent = "first\nsecond\n";
    public const int CommentedLine = 2;
    public const string PullComment = "Why this line?";

    /// <summary>A merged pull request that closes nothing.</summary>
    public const string MergedPullTitle = "Fix a typo";
    public const string MergedPullBranch = "fix/typo";

    public const string TargetBranch = "main";

    /// <summary>The path of a private workspace.</summary>
    public required string WorkspacePath { get; init; }

    /// <summary>The user that created everything.</summary>
    public required string Username { get; init; }

    /// <summary>A token of the user with only the permissions the README asks for.</summary>
    public required string Token { get; init; }

    public required string OpenItem { get; init; }

    public required string ClosedItem { get; init; }

    /// <summary>An open item that mentions the open item, and is linked to it in a way that depends on the vendor.</summary>
    public required string RelatedItem { get; init; }

    public required string OpenPull { get; init; }

    public required string MergedPull { get; init; }

    /// <summary>The commit of the open pull request.</summary>
    public required string CommitHash { get; init; }

    public required string MergeCommitHash { get; init; }
}
