namespace BoardHub.Core;

/// <summary>
/// Keeps responses of a platform, so that repeated requests don't have to be sent again. Implementations must be thread-safe,
/// and decide how long responses are kept. Exceptions they throw surface from the operation that needed the response.
/// </summary>
/// <remarks>
/// Keys do not tell users apart. Only share a cache, or the storage behind it, between platforms that use the same credentials;
/// otherwise users can get to see what only others have access to.
/// </remarks>
public interface IPlatformRequestCache
{
    /// <summary>Gets a response that was stored before.</summary>
    /// <param name="key">
    /// Identifies the request, including its host. Case-sensitive, and possibly several kilobytes long with any characters in it,
    /// so hash it if the storage is limited in that regard.
    /// </param>
    /// <param name="timeProvider">The clock of the platform, to use for everything that depends on time.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The response exactly as it was stored, or null to send the request.</returns>
    public Task<string?> GetAsync(string key, TimeProvider timeProvider, CancellationToken cancellationToken);

    /// <summary>Stores a response, replacing any earlier one. Only called for successful requests.</summary>
    /// <param name="key">Identifies the request, as in <see cref="GetAsync"/>.</param>
    /// <param name="response">The response, in a format that is not meant to be interpreted.</param>
    /// <param name="timeProvider">The clock of the platform, to use for everything that depends on time.</param>
    /// <param name="cancellationToken">Cancels storing the response.</param>
    /// <returns>A task that completes when the response is stored.</returns>
    public Task SetAsync(string key, string response, TimeProvider timeProvider, CancellationToken cancellationToken);
}
