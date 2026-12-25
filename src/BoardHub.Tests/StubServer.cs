using System.Net;
using System.Text;

namespace BoardHub.Tests;

/// <summary>Answers requests from a fixed set of responses and records what was sent.</summary>
internal sealed class StubServer : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<HttpResponseMessage>> _responses = [];

    public List<(string Request, string? Authorization, string? Body)> Requests { get; } = [];

    /// <summary>The host of every request.</summary>
    public List<string> Hosts { get; } = [];

    /// <summary>Queues a response; a request fails the test when nothing is queued for it.</summary>
    public StubServer On(
        string request,
        string body,
        HttpStatusCode status = HttpStatusCode.OK,
        string? link = null,
        string? location = null,
        string type = "application/json")
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, type) };
        if (link is not null)
            response.Headers.Add("Link", link);
        if (location is not null)
            response.Headers.Location = new Uri(location);

        if (!_responses.TryGetValue(request, out var queue))
            _responses[request] = queue = new();
        queue.Enqueue(response);
        return this;
    }

    public HttpClient CreateClient() => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = $"{request.Method} {request.RequestUri!.PathAndQuery}";
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_responses)
        {
            Requests.Add((key, request.Headers.Authorization?.ToString(), body));
            Hosts.Add(request.RequestUri.Host);
            return _responses.TryGetValue(key, out var queue) && queue.Count > 0
                ? queue.Dequeue()
                : throw new InvalidOperationException($"Unexpected request: {key}");
        }
    }
}
