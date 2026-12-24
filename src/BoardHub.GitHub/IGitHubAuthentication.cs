namespace BoardHub.GitHub;

/// <summary>Authenticates requests to the GitHub web API. Implementations must be thread-safe.</summary>
public interface IGitHubAuthentication
{
    /// <summary>Adds the credentials to a request that is about to be sent.</summary>
    public Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}
