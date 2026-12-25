#if !NET8_0_OR_GREATER
namespace BoardHub.Core.Internal;

/// <summary>Members that older target frameworks lack, so callers can use the same code everywhere.</summary>
internal static class Polyfills
{
    extension(Task)
    {
        public static Task Delay(TimeSpan delay, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            timeProvider.Delay(delay, cancellationToken);
    }

#if NETSTANDARD2_0
    // Responses are buffered before they are returned, so there is nothing left to cancel while reading.
    extension(HttpContent content)
    {
        public Task<string> ReadAsStringAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return content.ReadAsStringAsync();
        }

        public Task<Stream> ReadAsStreamAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return content.ReadAsStreamAsync();
        }
    }
#endif
}
#endif
