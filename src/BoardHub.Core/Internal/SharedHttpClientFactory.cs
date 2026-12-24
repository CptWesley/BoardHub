using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace BoardHub.Core.Internal;

/// <summary>
/// The one connection pool of the process, so platforms own nothing that needs disposing.
/// The factory is thread-safe and replaces its handler periodically: old connections are closed once unused, and new
/// ones resolve DNS again. That only works when clients are short-lived, so create one per request and never store it.
/// </summary>
internal static class SharedHttpClientFactory
{
    private const string ClientName = "BoardHub";

    private static readonly IHttpClientFactory Factory = CreateFactory();

    public static HttpClient CreateClient() => Factory.CreateClient(ClientName);

    private static IHttpClientFactory CreateFactory()
    {
        var services = new ServiceCollection();
        services.AddHttpClient(ClientName)
            .SetHandlerLifetime(TimeSpan.FromMinutes(2))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                // WebApiClient follows redirects itself, as the handler would drop the credentials.
                AllowAutoRedirect = false,
                // The handler is shared, so cookies would leak one user's session into another user's requests.
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            });

        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
    }
}
