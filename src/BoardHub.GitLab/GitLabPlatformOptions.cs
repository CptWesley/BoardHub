using BoardHub.Core;

namespace BoardHub.GitLab;

#pragma warning disable QW0011 // Consumers of .NET Standard may use a C# version without init-only properties.

/// <summary>Options for a <see cref="GitLabPlatform"/>. They are read once, when the platform is created.</summary>
public sealed class GitLabPlatformOptions
{
    /// <summary>
    /// The address of a self-managed GitLab instance, such as "https://gitlab.example.com"; null for gitlab.com.
    /// </summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>Authenticates the requests; null for anonymous access, which only reaches public projects.</summary>
    public IGitLabAuthentication? Authentication { get; set; }

    /// <summary>Keeps responses to avoid repeated requests; null to send every request.</summary>
    public IPlatformRequestCache? Cache { get; set; }

    /// <summary>The clock for everything that depends on time, such as renewing tokens; null for the system clock.</summary>
    public TimeProvider? TimeProvider { get; set; }
}
