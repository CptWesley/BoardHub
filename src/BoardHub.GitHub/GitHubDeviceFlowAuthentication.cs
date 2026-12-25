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
    public GitHubDeviceFlowAuthentication(
        string clientId, Func<DeviceCodePrompt, CancellationToken, Task> prompt, string scope = "repo")
        : this(clientId, prompt, scope, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GitHubDeviceFlowAuthentication(
        string clientId,
        Func<DeviceCodePrompt, CancellationToken, Task> prompt,
        string scope,
        Func<HttpClient> createClient)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("The client ID is empty.", nameof(clientId));

        _flow = new DeviceFlow(
            new Uri("https://github.com/login/device/code"),
            new Uri("https://github.com/login/oauth/access_token"),
            clientId,
            scope ?? throw new ArgumentNullException(nameof(scope)),
            prompt ?? throw new ArgumentNullException(nameof(prompt)),
            createClient);
    }

    /// <inheritdoc/>
    public Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        AuthenticateAsync(request, TimeProvider.System, cancellationToken);

    /// <summary>Lets a platform supply its own clock, as this instance can be shared between platforms.</summary>
    internal Task AuthenticateAsync(HttpRequestMessage request, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        _flow.AuthenticateAsync(request, timeProvider, cancellationToken);
}
