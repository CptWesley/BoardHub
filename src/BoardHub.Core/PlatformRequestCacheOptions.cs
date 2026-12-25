namespace BoardHub.Core;

#pragma warning disable QW0011 // Consumers of .NET Standard may use a C# version without init-only properties.

/// <summary>
/// Limits for a <see cref="PlatformRequestCache"/>, which can be combined. They are read once, when the cache is created.
/// </summary>
public sealed class PlatformRequestCacheOptions
{
    /// <summary>How many requests to keep the response of; null for no limit.</summary>
    public int? MaxRequests { get; set; }

    /// <summary>How long to keep responses, by the clock of the platform; null for no limit.</summary>
    public TimeSpan? MaxAge { get; set; }

    /// <summary>
    /// How many bytes all keys and responses may take up together, at two bytes per character; null for no limit. The overhead
    /// of the cache itself is not included.
    /// </summary>
    public long? MaxBytes { get; set; }
}
