namespace BoardHub.AzureDevOps;

/// <summary>Authenticates requests to the Azure DevOps web API. Implementations must be thread-safe.</summary>
public interface IAzureDevOpsAuthentication
{
    /// <summary>Adds the credentials to a request that is about to be sent.</summary>
    /// <param name="request">The request to add the credentials to.</param>
    /// <param name="timeProvider">The clock of the platform, to use for everything that depends on time.</param>
    /// <param name="cancellationToken">Cancels obtaining the credentials.</param>
    /// <returns>A task that completes when the request can be sent.</returns>
    public Task AuthenticateAsync(HttpRequestMessage request, TimeProvider timeProvider, CancellationToken cancellationToken);
}
