using System.Net.Http.Headers;

namespace BoardHub.Gitea;

/// <summary>
/// Authenticates with an access token of Gitea, which needs the read:repository and read:issue scopes.
/// </summary>
public sealed class GiteaPatAuthentication : IGiteaAuthentication
{
    private readonly AuthenticationHeaderValue _header;

    /// <summary>Initializes a new instance of the <see cref="GiteaPatAuthentication"/> class.</summary>
    /// <param name="token">The access token.</param>
    /// <exception cref="ArgumentException">The token is empty.</exception>
    public GiteaPatAuthentication(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("The access token is empty.", nameof(token));

        _header = new AuthenticationHeaderValue("Bearer", token);
    }

    /// <inheritdoc/>
    public Task AuthenticateAsync(HttpRequestMessage request, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = _header;
        return Task.CompletedTask;
    }
}
