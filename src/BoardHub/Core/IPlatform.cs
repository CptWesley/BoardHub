namespace BoardHub.Core;

/// <summary>
/// Read-only access to a vendor's project information. Implementations are thread-safe.
/// Requests the vendor rejects surface as <see cref="PlatformException"/>.
/// </summary>
public interface IPlatform
{
    /// <summary>The display name of the vendor.</summary>
    public string Name { get; }

    /// <summary>Gets a workspace, or null when it does not exist or is hidden from the authenticated user.</summary>
    /// <param name="path">
    /// The slash-separated path of the workspace: "owner/repository" for GitHub, Gitea and Forgejo, "group/project" with any
    /// number of subgroups in between for GitLab, "organization/project" or "organization/project/repository" for Azure DevOps.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The workspace, or null.</returns>
    /// <exception cref="ArgumentException">The path does not have the format the vendor expects.</exception>
    public Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default);
}
