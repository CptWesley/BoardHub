using System.Net.Http.Headers;

namespace BoardHub.GitHub;

/// <summary>Authenticates with a classic or fine-grained personal access token.</summary>
public sealed class GitHubPatAuthentication : IGitHubAuthentication
{
    private readonly AuthenticationHeaderValue _header;

    /// <summary>Initializes a new instance of the <see cref="GitHubPatAuthentication"/> class.</summary>
    /// <param name="token">The personal access token.</param>
    /// <exception cref="ArgumentException">The token is empty.</exception>
    public GitHubPatAuthentication(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("The personal access token is empty.", nameof(token));

        _header = new AuthenticationHeaderValue("Bearer", token);
    }

    /// <inheritdoc/>
    public Task AuthenticateAsync(HttpRequestMessage request, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = _header;
        return Task.CompletedTask;
    }
}
