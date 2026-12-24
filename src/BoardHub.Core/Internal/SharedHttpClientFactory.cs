using System.Net;

namespace BoardHub.Core.Internal;

/// <summary>
/// The one connection pool of the process, so platforms own nothing that needs disposing. Thread-safe.
/// Connections are replaced periodically, so that DNS is resolved again. On .NET Standard that only works when clients are
/// short-lived, so create one per request and never store it.
/// </summary>
internal static class SharedHttpClientFactory
{
    private static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(2);

#if NETSTANDARD2_0
    private static readonly RotatingHandler Handler = new(CreateHandler, ConnectionLifetime, TimeProvider.System);

    public static HttpClient CreateClient() => new(Handler.Get(), disposeHandler: false);
#else
    private static readonly HttpMessageHandler Handler = CreateHandler();

    public static HttpClient CreateClient() => new(Handler, disposeHandler: false);
#endif

    private static HttpMessageHandler CreateHandler() =>
#if NETSTANDARD2_0
        new HttpClientHandler
        {
#else
        new SocketsHttpHandler
        {
            PooledConnectionLifetime = ConnectionLifetime,
#endif
            // WebApiClient follows redirects itself, as the handler would drop the credentials.
            AllowAutoRedirect = false,
            // The handler is shared, so cookies would leak one user's session into another user's requests.
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };
}
