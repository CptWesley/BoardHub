using System.Net.Http.Headers;
using System.Text.Json;

namespace BoardHub.Core.Internal;

/// <summary>
/// Signs a user in with the OAuth 2.0 device authorization grant (RFC 8628) when the first request is sent, and keeps
/// the tokens in memory. Thread-safe: concurrent requests share one sign-in.
/// </summary>
/// <param name="deviceCodeEndpoint">Issues the codes.</param>
/// <param name="tokenEndpoint">Issues and refreshes the tokens.</param>
/// <param name="clientId">The app registration to sign in to.</param>
/// <param name="scope">The space-separated scopes to request.</param>
/// <param name="prompt">Shows the code to the user.</param>
/// <param name="createClient">Creates a client for a single request.</param>
internal sealed class DeviceFlow(
    Uri deviceCodeEndpoint,
    Uri tokenEndpoint,
    string clientId,
    string scope,
    Func<DeviceCodePrompt, CancellationToken, Task> prompt,
    Func<HttpClient> createClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private AuthenticationHeaderValue? _header;
    private string? _refreshToken;
    private DateTimeOffset _refreshAt;

    /// <summary>Adds the access token to a request, after obtaining one if needed.</summary>
    /// <param name="request">The request to add the token to.</param>
    /// <param name="timeProvider">Tells when tokens expire and waits between polls.</param>
    /// <param name="cancellationToken">Cancels signing in.</param>
    public async Task AuthenticateAsync(HttpRequestMessage request, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_header is null || timeProvider.GetUtcNow() >= _refreshAt)
            {
                var token = await RefreshAsync().ConfigureAwait(false)
                    ?? await SignInAsync(timeProvider, cancellationToken).ConfigureAwait(false);
                _header = new AuthenticationHeaderValue("Bearer", token.AccessToken);
                _refreshToken = token.RefreshToken ?? _refreshToken;
                _refreshAt = token.ExpiresIn is { } seconds
                    ? timeProvider.GetUtcNow().AddSeconds(seconds) - ExpiryMargin
                    : DateTimeOffset.MaxValue;
            }

            request.Headers.Authorization = _header;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Returns null when the user has to sign in again.</summary>
    private async Task<TokenDto?> RefreshAsync()
    {
        if (_refreshToken is null)
            return null;

        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = _refreshToken,
            ["scope"] = scope,
        };

        // Not cancellable: GitHub's refresh tokens work only once, so abandoning the response would lose the session.
        var token = await PostAsync<TokenDto>(tokenEndpoint, form, CancellationToken.None).ConfigureAwait(false);
        if (token.Error is null)
            return token;

        _refreshToken = null;
        return null;
    }

    private async Task<TokenDto> SignInAsync(TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var codeForm = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = scope,
        };
        var code = await PostAsync<DeviceCodeDto>(deviceCodeEndpoint, codeForm, cancellationToken).ConfigureAwait(false);
        if (code.Error is not null)
            throw Rejected(code);

        await prompt(
            new DeviceCodePrompt(code.UserCode, new Uri(code.VerificationUri), timeProvider.GetUtcNow().AddSeconds(code.ExpiresIn)),
            cancellationToken).ConfigureAwait(false);

        var tokenForm = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["device_code"] = code.DeviceCode,
        };

        // Ends at the latest when the code expires, as the vendor then answers with an error.
        var interval = TimeSpan.FromSeconds(code.Interval);
        while (true)
        {
            await Task.Delay(interval, timeProvider, cancellationToken).ConfigureAwait(false);
            var token = await PostAsync<TokenDto>(tokenEndpoint, tokenForm, cancellationToken).ConfigureAwait(false);

            switch (token.Error)
            {
                case null:
                    return token;
                case "authorization_pending":
                    break;
                case "slow_down":
                    interval += TimeSpan.FromSeconds(5);
                    break;
                default:
                    throw Rejected(token);
            }
        }
    }

    private async Task<T> PostAsync<T>(Uri endpoint, Dictionary<string, string> form, CancellationToken cancellationToken)
        where T : ResponseDto
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await createClient().SendAsync(request, cancellationToken).ConfigureAwait(false);

        T? result = null;
        try
        {
            result = JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false), JsonOptions);
        }
        catch (JsonException)
        {
            // Reported below.
        }

        // The status says little: GitHub reports pending sign-ins with 200, Entra with 400. An outage must not look like a
        // rejection though, as that would discard the refresh token.
        if (result is null || (int)response.StatusCode >= 500 || (result.Error is null && !(response.IsSuccessStatusCode && result.IsComplete)))
        {
            throw new PlatformException(
                $"{endpoint.Host} responded unexpectedly to a sign-in request with {(int)response.StatusCode} ({response.ReasonPhrase}).",
                response.StatusCode);
        }

        return result;
    }

    private PlatformException Rejected(ResponseDto response) =>
        new($"{tokenEndpoint.Host} rejected the sign-in: {response.ErrorDescription ?? response.Error}");

    internal abstract class ResponseDto
    {
        public string? Error { get; set; }
        public string? ErrorDescription { get; set; }

        /// <summary>Whether a successful response has everything that is needed.</summary>
        public abstract bool IsComplete { get; }
    }

    internal sealed class DeviceCodeDto : ResponseDto
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string UserCode { get; set; } = string.Empty;
        public string VerificationUri { get; set; } = string.Empty;
        public int ExpiresIn { get; set; }

        /// <summary>The seconds between polls; the standard prescribes 5 when it is left out.</summary>
        public int Interval { get; set; } = 5;

        public override bool IsComplete =>
            DeviceCode != string.Empty && UserCode != string.Empty && Uri.TryCreate(VerificationUri, UriKind.Absolute, out _);
    }

    internal sealed class TokenDto : ResponseDto
    {
        public string AccessToken { get; set; } = string.Empty;

        /// <summary>Null when the token does not expire.</summary>
        public int? ExpiresIn { get; set; }
        public string? RefreshToken { get; set; }

        public override bool IsComplete => AccessToken != string.Empty;
    }
}
