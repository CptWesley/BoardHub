using System.Net;
using System.Net.Sockets;
using System.Text;

namespace BoardHub.Tests;

public class SharedHttpClientFactoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Guards against package versions that compile but don't work together on one of the target frameworks.</summary>
    [Fact]
    public async Task Client_SendsRequestsWithoutFollowingRedirectsOrKeepingCookies()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
            for (var i = 0; i < 2; i++)
            {
                var answer = AnswerAsync(listener);
                using var response = await SharedHttpClientFactory.CreateClient().GetAsync(uri, Token);

                Assert.Equal(HttpStatusCode.Found, response.StatusCode);
                Assert.DoesNotContain("Cookie:", await answer);
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string> AnswerAsync(TcpListener listener)
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        var request = new StringBuilder();
        while (await reader.ReadLineAsync() is { Length: > 0 } line)
            request.AppendLine(line);

        var response = "HTTP/1.1 302 Found\r\nLocation: /next\r\nSet-Cookie: a=b\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        using var content = new MemoryStream(Encoding.ASCII.GetBytes(response));
        await content.CopyToAsync(stream, 1024, Token);
        return request.ToString();
    }
}
