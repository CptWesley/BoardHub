using System.Net;

namespace BoardHub.Core;

/// <summary>The vendor rejected a request or returned something unusable.</summary>
/// <param name="message">Describes what went wrong.</param>
/// <param name="statusCode">The HTTP status code of the response, or null when there was none.</param>
/// <param name="innerException">The exception that caused this one, if any.</param>
public sealed class PlatformException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>The HTTP status code of the response, if there was one.</summary>
    public HttpStatusCode? StatusCode { get; } = statusCode;
}
