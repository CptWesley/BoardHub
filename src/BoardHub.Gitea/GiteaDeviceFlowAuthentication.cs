using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.Gitea;

/// <summary>
/// Lets a user sign in with a browser on any device. The first request asks for it and waits until the user is done;
/// so does a later one when the session has ended and can't be renewed. Tokens are only kept in memory, so share one
/// instance between platforms. Requires Gitea 29 or later.
/// </summary>
public sealed class GiteaDeviceFlowAuthentication : IGiteaAuthentication
{
    private readonly DeviceFlow _flow;

    /// <summary>Initializes a new instance of the <see cref="GiteaDeviceFlowAuthentication"/> class.</summary>
    /// <param name="clientId">
    /// The client ID of a Gitea OAuth2 application that is not confidential and has the device flow enabled.
    /// </param>
    /// <param name="prompt">Shows the code and the address to the user. The sign-in continues when it returns.</param>
    /// <param name="scope">The space-separated scopes to request.</param>
    /// <param name="baseAddress">
    /// The address of the Gitea instance to sign in to, which must be the one the platform reads from; null for gitea.com.
    /// </param>
    /// <exception cref="ArgumentException">The client ID is empty, or the address is not an absolute HTTP address.</exception>
    public GiteaDeviceFlowAuthentication(
        string clientId,
        Func<DeviceCodePrompt, CancellationToken, Task> prompt,
        string scope = "read:repository read:issue",
        Uri? baseAddress = null)
        : this(clientId, prompt, scope, baseAddress, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GiteaDeviceFlowAuthentication(
        string clientId,
        Func<DeviceCodePrompt, CancellationToken, Task> prompt,
        string scope,
        Uri? baseAddress,
        Func<HttpClient> createClient)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("The client ID is empty.", nameof(clientId));

        var root = Parsing.BaseAddress(baseAddress ?? GiteaPlatform.DefaultAddress, nameof(baseAddress));
        _flow = new DeviceFlow(
            new Uri(root, "login/oauth/device_authorization"),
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
