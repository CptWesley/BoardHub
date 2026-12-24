using System.Net.Http.Headers;

namespace BoardHub.GitHub;

/// <summary>Authenticates with a classic or fine-grained personal access token.</summary>
public sealed class GitHubPatAuthentication : IGitHubAuthentication
{
    private readonly AuthenticationHeaderValue _header;

    public GitHubPatAuthentication(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("The personal access token is empty.", nameof(token));

        _header = new AuthenticationHeaderValue("Bearer", token);
    }

    public Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = _header;
        return Task.CompletedTask;
    }
}
