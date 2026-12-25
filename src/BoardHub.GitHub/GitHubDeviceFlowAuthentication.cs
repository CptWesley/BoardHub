using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.GitHub;

/// <summary>
/// Lets a user sign in with a browser on any device. The first request asks for it and waits until the user is done;
/// so does a later one when the session has ended and can't be renewed. Tokens are only kept in memory, so share one
/// instance between platforms.
/// </summary>
public sealed class GitHubDeviceFlowAuthentication : IGitHubAuthentication
{
    private readonly DeviceFlow _flow;

    /// <summary>Initializes a new instance of the <see cref="GitHubDeviceFlowAuthentication"/> class.</summary>
    /// <param name="clientId">The client ID of a GitHub App or OAuth app that has the device flow enabled.</param>
    /// <param name="prompt">Shows the code and the address to the user. The sign-in continues when it returns.</param>
    /// <param name="scope">
    /// The space-separated scopes an OAuth app requests. The default covers private repositories, for which GitHub has no
    /// read-only scope; empty only reaches public ones. GitHub Apps have permissions instead, which can be read-only.
    /// </param>
    /// <param name="baseAddress">
    /// The address of the GitHub Enterprise Server to sign in to, which must be the one the platform reads from; null for
    /// github.com.
    /// </param>
    /// <exception cref="ArgumentException">The client ID is empty, or the address is not an absolute HTTP address.</exception>
    public GitHubDeviceFlowAuthentication(
        string clientId, Func<DeviceCodePrompt, CancellationToken, Task> prompt, string scope = "repo", Uri? baseAddress = null)
        : this(clientId, prompt, scope, baseAddress, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GitHubDeviceFlowAuthentication(
        string clientId,
        Func<DeviceCodePrompt, CancellationToken, Task> prompt,
        string scope,
        Uri? baseAddress,
        Func<HttpClient> createClient)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("The client ID is empty.", nameof(clientId));

        var root = GitHubAddress.Normalize(baseAddress, nameof(baseAddress));
        _flow = new DeviceFlow(
            new Uri(root, "login/device/code"),
            new Uri(root, "login/oauth/access_token"),
            clientId,
            scope ?? throw new ArgumentNullException(nameof(scope)),
            prompt ?? throw new ArgumentNullException(nameof(prompt)),
            createClient);
    }

    /// <inheritdoc/>
    public Task AuthenticateAsync(HttpRequestMessage request, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        _flow.AuthenticateAsync(request, timeProvider, cancellationToken);
}
