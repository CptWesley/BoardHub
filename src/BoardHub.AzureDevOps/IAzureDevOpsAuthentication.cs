namespace BoardHub.AzureDevOps;

/// <summary>Authenticates requests to the Azure DevOps web API. Implementations must be thread-safe.</summary>
public interface IAzureDevOpsAuthentication
{
    /// <summary>Adds the credentials to a request that is about to be sent.</summary>
    public Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}
