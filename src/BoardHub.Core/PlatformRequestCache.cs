namespace BoardHub.Core;

/// <summary>
/// Keeps responses in memory, forever unless the options limit that. The responses that were stored first are removed first,
/// no matter how often they are used. Thread-safe.
/// </summary>
/// <remarks><inheritdoc cref="IPlatformRequestCache" path="/remarks/node()"/></remarks>
public sealed class PlatformRequestCache : IPlatformRequestCache
{
#pragma warning disable IDE0330, S9422 // .NET Standard has no System.Threading.Lock.
    private readonly object _gate = new();
#pragma warning restore IDE0330, S9422
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _oldestFirst = [];
    private readonly int? _maxRequests;
    private readonly TimeSpan? _maxAge;
    private readonly long? _maxBytes;
    private long _bytes;

    /// <summary>Initializes a new instance of the <see cref="PlatformRequestCache"/> class.</summary>
    /// <param name="options">The options; null for the defaults, which keep everything forever.</param>
    /// <exception cref="ArgumentException">A limit is not positive.</exception>
    public PlatformRequestCache(PlatformRequestCacheOptions? options = null)
    {
        _maxRequests = options?.MaxRequests;
        _maxAge = options?.MaxAge;
        _maxBytes = options?.MaxBytes;

        if (_maxRequests <= 0 || _maxAge <= TimeSpan.Zero || _maxBytes <= 0)
            throw new ArgumentException("The limits of a cache must be positive, or null for no limit.", nameof(options));
    }

    /// <inheritdoc/>
    public Task<string?> GetAsync(string key, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            RemoveExpired(timeProvider);
            return Task.FromResult(_entries.TryGetValue(key, out var node) ? node.Value.Response : null);
        }
    }

    /// <summary>
    /// Stores a response, replacing any earlier one. A response that is too large to ever fit is not stored, rather than
    /// removing all others for it.
    /// </summary>
    /// <inheritdoc/>
    public Task SetAsync(string key, string response, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            RemoveExpired(timeProvider);
            if (_entries.TryGetValue(key, out var earlier))
                Remove(earlier);

            var entry = new Entry(key, response, timeProvider.GetTimestamp());
            if (entry.Bytes > _maxBytes)
                return Task.CompletedTask;

            _entries.Add(key, _oldestFirst.AddLast(entry));
            _bytes += entry.Bytes;

            while ((_entries.Count > _maxRequests || _bytes > _maxBytes) && _oldestFirst.First is { } oldest)
                Remove(oldest);
        }

        return Task.CompletedTask;
    }

    private void RemoveExpired(TimeProvider timeProvider)
    {
        while (_oldestFirst.First is { } oldest && timeProvider.GetElapsedTime(oldest.Value.StoredAt) > _maxAge)
            Remove(oldest);
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _oldestFirst.Remove(node);
        _entries.Remove(node.Value.Key);
        _bytes -= node.Value.Bytes;
    }

    private sealed class Entry(string key, string response, long storedAt)
    {
        public string Key => key;

        public string Response => response;

        public long StoredAt => storedAt;

        public long Bytes => ((long)key.Length + response.Length) * sizeof(char);
    }
}
