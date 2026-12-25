namespace BoardHub.GitHub;

/// <summary>Authenticates requests to the GitHub web API. Implementations must be thread-safe.</summary>
public interface IGitHubAuthentication
{
    /// <summary>Adds the credentials to a request that is about to be sent.</summary>
    /// <param name="request">The request to add the credentials to.</param>
    /// <param name="cancellationToken">Cancels obtaining the credentials.</param>
    /// <returns>A task that completes when the request can be sent.</returns>
    public Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}
