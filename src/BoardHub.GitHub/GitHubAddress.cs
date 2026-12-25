using BoardHub.Core.Internal;

namespace BoardHub.GitHub;

/// <summary>Addresses of github.com or a GitHub Enterprise Server, which always is at the root of its host.</summary>
internal static class GitHubAddress
{
    private static readonly Uri Default = new("https://github.com/");
    private static readonly Uri DefaultApi = new("https://api.github.com/");

    /// <summary>Checks and normalizes the address of an instance; null for github.com.</summary>
    public static Uri Normalize(Uri? address, string parameterName) =>
        new(Parsing.BaseAddress(address ?? Default, parameterName), "/");

    /// <summary>Gets the address of the REST API, which only github.com has on a separate host.</summary>
    /// <param name="root">The normalized address of the instance.</param>
    public static Uri GetApi(Uri root) => root.Host == Default.Host ? DefaultApi : new Uri(root, "api/v3/");
}
