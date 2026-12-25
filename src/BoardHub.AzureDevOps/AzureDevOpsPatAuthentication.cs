using System.Net.Http.Headers;
using System.Text;

namespace BoardHub.AzureDevOps;

/// <summary>Authenticates with a personal access token. It needs the scopes Work Items (Read) and Code (Read).</summary>
public sealed class AzureDevOpsPatAuthentication : IAzureDevOpsAuthentication
{
    private readonly AuthenticationHeaderValue _header;

    /// <summary>Initializes a new instance of the <see cref="AzureDevOpsPatAuthentication"/> class.</summary>
    /// <param name="token">The personal access token.</param>
    /// <exception cref="ArgumentException">The token is empty.</exception>
    public AzureDevOpsPatAuthentication(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("The personal access token is empty.", nameof(token));

        // Basic authentication with an empty user name.
        _header = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($":{token}")));
    }

    /// <inheritdoc/>
    public Task AuthenticateAsync(HttpRequestMessage request, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = _header;
        return Task.CompletedTask;
    }
}
