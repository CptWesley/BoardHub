using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.AzureDevOps;

/// <summary>
/// Lets a user sign in to Microsoft Entra with a browser on any device. The first request asks for it and waits until
/// the user is done; so does a later one when the session has ended and can't be renewed. Tokens are only kept in memory,
/// so share one instance between platforms. Personal Microsoft accounts are not supported; use a personal access token.
/// </summary>
public sealed class AzureDevOpsDeviceFlowAuthentication : IAzureDevOpsAuthentication
{
    // The fixed ID of Azure DevOps in every tenant, with the permissions of the app registration.
    private const string Scope = "499b84ac-1321-427f-aa17-267ca6975798/.default offline_access";

    private readonly DeviceFlow _flow;

    /// <summary>Initializes a new instance of the <see cref="AzureDevOpsDeviceFlowAuthentication"/> class.</summary>
    /// <param name="clientId">
    /// The client ID of an Entra app registration that allows public client flows and has the delegated Azure DevOps
    /// permissions vso.work and vso.code.
    /// </param>
    /// <param name="prompt">Shows the code and the address to the user. The sign-in continues when it returns.</param>
    /// <param name="tenant">
    /// The ID or domain of the tenant to sign in to. The default accepts any work or school account, which requires a
    /// multitenant app registration.
    /// </param>
    public AzureDevOpsDeviceFlowAuthentication(
        string clientId, Func<DeviceCodePrompt, CancellationToken, Task> prompt, string tenant = "organizations")
        : this(clientId, prompt, tenant, SharedHttpClientFactory.CreateClient)
    {
    }

    internal AzureDevOpsDeviceFlowAuthentication(
        string clientId,
        Func<DeviceCodePrompt, CancellationToken, Task> prompt,
        string tenant,
        Func<HttpClient> createClient)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("The client ID is empty.", nameof(clientId));
        if (string.IsNullOrWhiteSpace(tenant))
            throw new ArgumentException("The tenant is empty.", nameof(tenant));

        var authority = $"https://login.microsoftonline.com/{Uri.EscapeDataString(tenant)}/oauth2/v2.0";
        _flow = new DeviceFlow(
            new Uri($"{authority}/devicecode"),
            new Uri($"{authority}/token"),
            clientId,
            Scope,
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
