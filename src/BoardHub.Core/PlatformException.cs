using System.Net;

namespace BoardHub.Core;

/// <summary>The vendor rejected a request or returned something unusable.</summary>
public sealed class PlatformException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>The HTTP status code of the response, if there was one.</summary>
    public HttpStatusCode? StatusCode { get; } = statusCode;
}
