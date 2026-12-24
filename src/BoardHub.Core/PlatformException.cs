using System.Net;

namespace BoardHub.Core;

/// <summary>The vendor rejected a request or returned something unusable.</summary>
public sealed class PlatformException : Exception
{
    public PlatformException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }

    /// <summary>The HTTP status code of the response, if there was one.</summary>
    public HttpStatusCode? StatusCode { get; }
}
