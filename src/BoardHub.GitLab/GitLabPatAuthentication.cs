using System.Net.Http.Headers;

namespace BoardHub.GitLab;

/// <summary>Authenticates with a personal, group or project access token, which needs the read_api scope.</summary>
public sealed class GitLabPatAuthentication : IGitLabAuthentication
{
    private readonly AuthenticationHeaderValue _header;

    /// <summary>Initializes a new instance of the <see cref="GitLabPatAuthentication"/> class.</summary>
    /// <param name="token">The access token.</param>
    /// <exception cref="ArgumentException">The token is empty.</exception>
    public GitLabPatAuthentication(string token)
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
