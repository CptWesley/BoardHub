using System.Collections;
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
/// <param name="timeProvider">The clock of the platform, for the cache.</param>
/// <param name="isAnonymous">Whether requests are sent without credentials.</param>
/// <param name="cache">Keeps successful responses; null to send every request.</param>
internal sealed class WebApiClient(
    Uri baseAddress,
    JsonSerializerOptions jsonOptions,
    Func<HttpRequestMessage, CancellationToken, Task> prepareRequest,
    Func<HttpClient> createClient,
    TimeProvider timeProvider,
    bool isAnonymous,
    IPlatformRequestCache? cache = null)
{
    private const int MaxRedirects = 5;

    /// <summary>Whether requests are sent without credentials, so that it is pointless to send those that need them.</summary>
    public bool IsAnonymous => isAnonymous;

    public async Task<T> GetAsync<T>(string uri, CancellationToken cancellationToken) where T : class
    {
        var (body, _) = await RequestAsync<T>(HttpMethod.Get, uri, null, null, cancellationToken).ConfigureAwait(false);
        return body;
    }

    /// <summary>Like <see cref="GetAsync"/>, but returns null when the resource does not exist.</summary>
    public async Task<T?> FindAsync<T>(string uri, CancellationToken cancellationToken) where T : class
    {
        var key = GetCacheKey(HttpMethod.Get, uri, null);
        if (await FindCachedAsync<T>(key, cancellationToken).ConfigureAwait(false) is { } cached)
            return cached.Body;

        using var response = await SendAsync(HttpMethod.Get, uri, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            return null;

        var (body, _) = await ReadAsync<T>(response, key, null, cancellationToken).ConfigureAwait(false);
        return body;
    }

    /// <summary>Sends a query. Everything that is posted must be read-only, as the response can come from the cache.</summary>
    /// <param name="uri">Where to send the query.</param>
    /// <param name="body">The query, which is serialized as JSON.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="isCacheable">Recognizes failures that are reported in a successful response; null when there are none.</param>
    public async Task<T> PostAsync<T>(
        string uri, object body, CancellationToken cancellationToken, Func<T, bool>? isCacheable = null) where T : class
    {
        var json = JsonSerializer.Serialize(body, jsonOptions);
        var (result, _) = await RequestAsync(HttpMethod.Post, uri, json, isCacheable, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Streams the elements of all pages, following the "next" links in the Link header.</summary>
    public IAsyncEnumerable<T> GetPagedAsync<T>(string uri, CancellationToken cancellationToken) =>
        GetPagedAsync<List<T>, T>(uri, page => page, null, cancellationToken);

    /// <summary>Like <see cref="GetPagedAsync{T}"/>, for pages that are more than a list.</summary>
    /// <param name="uri">The address of the first page.</param>
    /// <param name="getItems">Gets the elements of a page.</param>
    /// <param name="isCacheable">Recognizes pages that are not complete; null when they always are.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public async IAsyncEnumerable<TItem> GetPagedAsync<TPage, TItem>(
        string uri,
        Func<TPage, IEnumerable<TItem>> getItems,
        Func<TPage, bool>? isCacheable,
        [EnumeratorCancellation] CancellationToken cancellationToken) where TPage : class
    {
        for (string? next = uri; next is not null;)
        {
            (var page, next) = await RequestAsync(HttpMethod.Get, next, null, isCacheable, cancellationToken).ConfigureAwait(false);
            foreach (var item in getItems(page))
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

    private async Task<(T Body, string? NextPage)> RequestAsync<T>(
        HttpMethod method, string uri, string? json, Func<T, bool>? isCacheable, CancellationToken cancellationToken) where T : class
    {
        var key = GetCacheKey(method, uri, json);
        if (await FindCachedAsync<T>(key, cancellationToken).ConfigureAwait(false) is { } cached)
            return cached;

        using var response = await SendAsync(method, uri, json, cancellationToken).ConfigureAwait(false);
        return await ReadAsync(response, key, isCacheable, cancellationToken).ConfigureAwait(false);
    }

    private string GetCacheKey(HttpMethod method, string uri, string? json)
    {
        var key = $"{method} {new Uri(baseAddress, uri).AbsoluteUri}";
        return json is null ? key : $"{key}\n{json}";
    }

    // Cached responses consist of the link to the next page, which can be empty, a line break and the body.
    private async Task<(T Body, string? NextPage)?> FindCachedAsync<T>(string key, CancellationToken cancellationToken) where T : class
    {
        if (cache is null || await cache.GetAsync(key, timeProvider, cancellationToken).ConfigureAwait(false) is not { } cached)
            return null;

        var separator = cached.IndexOf('\n');
        return (Deserialize<T>(cached.Substring(separator + 1), null), separator > 0 ? cached.Substring(0, separator) : null);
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

    /// <summary>Reads a response, and caches it once it has turned out to be usable.</summary>
    private async Task<(T Body, string? NextPage)> ReadAsync<T>(
        HttpResponseMessage response, string key, Func<T, bool>? isCacheable, CancellationToken cancellationToken) where T : class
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

        var json = await response.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var body = Deserialize<T>(json, response.StatusCode);
        var nextPage = GetNextPage(response);
        if (cache is not null && isCacheable?.Invoke(body) != false)
            await cache.SetAsync(key, $"{nextPage}\n{json}", timeProvider, cancellationToken).ConfigureAwait(false);
        return (body, nextPage);
    }

    private T Deserialize<T>(string json, HttpStatusCode? status) where T : class
    {
        try
        {
            // Gitea can send null instead of an empty list.
            return JsonSerializer.Deserialize<T>(json, jsonOptions)
                ?? (typeof(IList).IsAssignableFrom(typeof(T)) ? JsonSerializer.Deserialize<T>("[]", jsonOptions) : null)
                ?? throw new PlatformException($"{baseAddress.Host} responded with an empty document.", status);
        }
        catch (JsonException exception)
        {
            throw new PlatformException($"{baseAddress.Host} responded with unexpected JSON.", status, exception);
        }
    }

    private static string? GetErrorMessage(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            // GitLab uses the names of OAuth for some errors, such as a token without the required scope.
            foreach (var name in (string[])["message", "error_description", "error"])
            {
                if (document.RootElement.TryGetProperty(name, out var message))
                    return message.ToString();
            }

            return null;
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
