namespace BoardHub.Core;

/// <summary>A single message in a discussion.</summary>
public interface IComment
{
    /// <summary>When the comment was posted, in UTC.</summary>
    public DateTime Timestamp { get; }

    /// <summary>Who wrote the comment: a login on GitHub, GitLab, Gitea and Forgejo, a display name on Azure DevOps.</summary>
    public string Author { get; }

    /// <summary>The text as stored by the vendor: Markdown or HTML.</summary>
    public string Content { get; }
}
