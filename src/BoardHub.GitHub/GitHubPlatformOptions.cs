using BoardHub.Core;

namespace BoardHub.GitHub;

#pragma warning disable QW0011 // Consumers of .NET Standard may use a C# version without init-only properties.

/// <summary>Options for a <see cref="GitHubPlatform"/>. They are read once, when the platform is created.</summary>
public sealed class GitHubPlatformOptions
{
    /// <summary>
    /// Authenticates the requests; null for anonymous access, which only reaches public repositories and has a low rate limit.
    /// </summary>
    public IGitHubAuthentication? Authentication { get; set; }

    /// <summary>Keeps responses to avoid repeated requests; null to send every request.</summary>
    public IPlatformRequestCache? Cache { get; set; }

    /// <summary>Tells the time and waits, which signing in with a device code needs; null for the system clock.</summary>
    public TimeProvider? TimeProvider { get; set; }
}
