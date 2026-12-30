using System.Net.Http.Headers;

namespace BoardHub.Forgejo;

/// <summary>
/// Authenticates with an access token of Forgejo, which needs the read:repository and read:issue scopes.
/// </summary>
public sealed class ForgejoPatAuthentication : IForgejoAuthentication
{
    private readonly AuthenticationHeaderValue _header;

    /// <summary>Initializes a new instance of the <see cref="ForgejoPatAuthentication"/> class.</summary>
    /// <param name="token">The access token.</param>
    /// <exception cref="ArgumentException">The token is empty.</exception>
    public ForgejoPatAuthentication(string token)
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
