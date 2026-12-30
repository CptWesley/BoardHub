namespace BoardHub.Core.Internal;

/// <summary>
/// Hands out a shared handler and replaces it once it is too old, for .NET Standard, where handlers can't limit the age of
/// their connections. Thread-safe.
/// </summary>
/// <param name="createHandler">Creates a new handler.</param>
/// <param name="lifetime">How long a handler is handed out.</param>
/// <param name="timeProvider">Tells how old the handler is.</param>
internal sealed class RotatingHandler(Func<HttpMessageHandler> createHandler, TimeSpan lifetime, TimeProvider timeProvider)
{
#pragma warning disable IDE0330, S9422 // .NET Standard has no System.Threading.Lock.
    private readonly object _gate = new();
#pragma warning restore IDE0330, S9422
    private HttpMessageHandler? _handler;
    private long _createdAt;

    public HttpMessageHandler Get()
    {
        lock (_gate)
        {
            if (_handler is null || timeProvider.GetElapsedTime(_createdAt) >= lifetime)
            {
                // The old handler is not disposed, as requests may still be using it. Its connections close once idle.
                _handler = createHandler();
                _createdAt = timeProvider.GetTimestamp();
            }

            return _handler;
        }
    }
}
