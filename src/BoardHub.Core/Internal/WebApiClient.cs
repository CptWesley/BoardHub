using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace BoardHub.Core.Internal;

/// <summary>Sends authenticated JSON requests to a single host. Thread-safe.</summary>
/// <param name="baseAddress">The address relative URIs are resolved against. Must end with a slash.</param>
/// <param name="jsonOptions">How to read and write bodies.</param>
/// <param name="prepareRequest">Adds the credentials and vendor-specific headers to a request.</param>
/// <param name="createClient">Creates a client for a single request.</param>
internal sealed class WebApiClient(
    Uri baseAddress,
    JsonSerializerOptions jsonOptions,
    Func<HttpRequestMessage, CancellationToken, Task> prepareRequest,
    Func<HttpClient> createClient)
{
    private const int MaxRedirects = 5;

    public async Task<T> GetAsync<T>(string uri, CancellationToken cancellationToken) where T : class
    {
        using var response = await SendAsync(HttpMethod.Get, uri, null, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Like <see cref="GetAsync"/>, but returns null when the resource does not exist.</summary>
    public async Task<T?> FindAsync<T>(string uri, CancellationToken cancellationToken) where T : class
    {
        using var response = await SendAsync(HttpMethod.Get, uri, null, cancellationToken).ConfigureAwait(false);
        return response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone
            ? null
            : await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> PostAsync<T>(string uri, object body, CancellationToken cancellationToken) where T : class
    {
        var json = JsonSerializer.Serialize(body, jsonOptions);
        using var response = await SendAsync(HttpMethod.Post, uri, json, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Streams the elements of all pages, following the "next" links in the Link header.</summary>
    public async IAsyncEnumerable<T> GetPagedAsync<T>(string uri, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (string? next = uri; next is not null;)
        {
            List<T> page;
            using (var response = await SendAsync(HttpMethod.Get, next, null, cancellationToken).ConfigureAwait(false))
            {
                page = await ReadAsync<List<T>>(response, cancellationToken).ConfigureAwait(false);
                next = GetNextPage(response);
            }

            foreach (var item in page)
                yield return item;
        }
    }

    public async Task<List<T>> GetAllPagesAsync<T>(string uri, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        await foreach (var item in GetPagedAsync<T>(uri, cancellationToken).ConfigureAwait(false))
            items.Add(item);
        return items;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string uri, string? json, CancellationToken cancellationToken)
    {
        var target = new Uri(baseAddress, uri);
        for (var redirects = 0; ;)
        {
            // Never send the credentials anywhere else, whatever a response links to.
            if (!IsSameOrigin(target))
                throw new PlatformException($"Refused to send credentials to '{target.Host}'.");

            using var request = new HttpRequestMessage(method, target);
            request.Headers.Accept.ParseAdd("application/json");
            if (json is not null)
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            await prepareRequest(request, cancellationToken).ConfigureAwait(false);

            var response = await createClient().SendAsync(request, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is not (301 or 302 or 307 or 308) || response.Headers.Location is not { } location)
                return response;

            using (response)
            {
                target = new Uri(target, location);
                if (!IsSameOrigin(target))
                {
                    throw new PlatformException(
                        $"{baseAddress.Host} redirected to '{target.Host}', probably to sign in; the credentials are missing, invalid or expired.",
                        response.StatusCode);
                }

                if (method != HttpMethod.Get || redirects == MaxRedirects)
                    throw new PlatformException($"{baseAddress.Host} returned an unexpected redirect.", response.StatusCode);
            }

            redirects++;
        }
    }

    private bool IsSameOrigin(Uri uri) =>
        Uri.Compare(uri, baseAddress, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    private async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken) where T : class
    {
        var isJson = response.Content?.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.OrdinalIgnoreCase) == true;
        if (!response.IsSuccessStatusCode)
        {
            var details = isJson ? GetErrorMessage(await response.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)) : null;
            throw new PlatformException(
                $"{baseAddress.Host} responded with {(int)response.StatusCode} ({response.ReasonPhrase}): {details ?? "no details"}",
                response.StatusCode);
        }

        // Azure DevOps can answer unauthenticated requests with a successful sign-in page.
        if (!isJson)
        {
            throw new PlatformException(
                $"{baseAddress.Host} did not respond with JSON; the credentials are probably missing, invalid or expired.",
                response.StatusCode);
        }

        try
        {
            using var stream = await response.Content!.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync<T>(stream, jsonOptions, cancellationToken).ConfigureAwait(false)
                ?? throw new PlatformException($"{baseAddress.Host} responded with an empty document.", response.StatusCode);
        }
        catch (JsonException exception)
        {
            throw new PlatformException($"{baseAddress.Host} responded with unexpected JSON.", response.StatusCode, exception);
        }
    }

    private static string? GetErrorMessage(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("message", out var message)
                    ? message.ToString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Link: <https://host/items?page=2>; rel="next", <https://host/items?page=9>; rel="last"
    private static string? GetNextPage(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out var values))
            return null;

        var link = values
            .SelectMany(value => value.Split(','))
            .FirstOrDefault(value => value.Contains("rel=\"next\""));
        if (link is null)
            return null;

        var start = link.IndexOf('<') + 1;
        return link.Substring(start, link.IndexOf('>') - start);
    }
}
