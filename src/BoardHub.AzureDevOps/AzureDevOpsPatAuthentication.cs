using System.Net.Http.Headers;
using System.Text;

namespace BoardHub.AzureDevOps;

/// <summary>Authenticates with a personal access token. It needs the scopes Work Items (Read) and Code (Read).</summary>
public sealed class AzureDevOpsPatAuthentication : IAzureDevOpsAuthentication
{
    private readonly AuthenticationHeaderValue _header;

    public AzureDevOpsPatAuthentication(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("The personal access token is empty.", nameof(token));

        // Basic authentication with an empty user name.
        _header = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($":{token}")));
    }

    public Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = _header;
        return Task.CompletedTask;
    }
}
