using BoardHub.AzureDevOps;
using BoardHub.Core;
using BoardHub.GitHub;

namespace BoardHub.Tests;

public class PlatformRequestCacheTests
{
    private readonly StubTimeProvider _time = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Task SetAsync(PlatformRequestCache cache, string key, string response) =>
        cache.SetAsync(key, response, _time, Token);

    /// <summary>Tells which of the keys "a" to "d" are in the cache.</summary>
    private async Task<string> GetKeysAsync(PlatformRequestCache cache)
    {
        var keys = string.Empty;
        foreach (var key in new[] { "a", "b", "c", "d" })
        {
            if (await cache.GetAsync(key, _time, Token) is not null)
                keys += key;
        }

        return keys;
    }

    [Fact]
    public async Task WithoutLimits_EverythingIsKept()
    {
        var cache = new PlatformRequestCache();
        for (var i = 0; i < 10_000; i++)
            await SetAsync(cache, $"{i}", $"response {i}");
        _time.Elapsed = TimeSpan.FromDays(10_000);

        for (var i = 0; i < 10_000; i++)
            Assert.Equal($"response {i}", await cache.GetAsync($"{i}", _time, Token));
        Assert.Null(await cache.GetAsync("other", _time, Token));
    }

    [Fact]
    public async Task Keys_AreCaseSensitive()
    {
        var cache = new PlatformRequestCache();
        await SetAsync(cache, "a", "1");

        Assert.Null(await cache.GetAsync("A", _time, Token));
    }

    [Fact]
    public async Task MaxRequests_RemovesWhatWasStoredFirst()
    {
        var cache = new PlatformRequestCache(new() { MaxRequests = 2 });
        await SetAsync(cache, "a", "1");
        await SetAsync(cache, "b", "1");
        Assert.Equal("ab", await GetKeysAsync(cache));

        // Storing a response again makes it the newest; reading it does not.
        await SetAsync(cache, "a", "2");
        await cache.GetAsync("b", _time, Token);
        await SetAsync(cache, "c", "1");

        Assert.Equal("ac", await GetKeysAsync(cache));
        Assert.Equal("2", await cache.GetAsync("a", _time, Token));
    }

    [Fact]
    public async Task MaxAge_RemovesWhatIsOlder()
    {
        var cache = new PlatformRequestCache(new() { MaxAge = TimeSpan.FromMinutes(5) });
        await SetAsync(cache, "a", "1");
        await SetAsync(cache, "b", "1");
        _time.Elapsed = TimeSpan.FromMinutes(3);
        await SetAsync(cache, "a", "2");

        _time.Elapsed = TimeSpan.FromMinutes(5);
        Assert.Equal("ab", await GetKeysAsync(cache));

        _time.Elapsed += TimeSpan.FromTicks(1);
        Assert.Equal("a", await GetKeysAsync(cache));

        _time.Elapsed = TimeSpan.FromMinutes(9);
        Assert.Equal(string.Empty, await GetKeysAsync(cache));
    }

    [Fact]
    public async Task MaxBytes_CountsKeysAndResponses()
    {
        // Every entry of one character for the key and four for the response takes up 10 bytes.
        var cache = new PlatformRequestCache(new() { MaxBytes = 30 });
        await SetAsync(cache, "a", "1234");
        await SetAsync(cache, "b", "1234");
        await SetAsync(cache, "c", "1234");
        Assert.Equal("abc", await GetKeysAsync(cache));

        // Replacing a response frees what the earlier one took up.
        await SetAsync(cache, "a", "4321");
        Assert.Equal("abc", await GetKeysAsync(cache));

        await SetAsync(cache, "d", "12345");
        Assert.Equal("ad", await GetKeysAsync(cache));
    }

    [Fact]
    public async Task MaxBytes_TooLargeResponseIsNotStored()
    {
        var cache = new PlatformRequestCache(new() { MaxBytes = 20 });
        await SetAsync(cache, "a", "1");
        await SetAsync(cache, "b", "1");

        await SetAsync(cache, "c", "1234567890");
        Assert.Equal("ab", await GetKeysAsync(cache));

        // The earlier response is outdated, so it must not be returned anymore.
        await SetAsync(cache, "a", "1234567890");
        Assert.Equal("b", await GetKeysAsync(cache));
    }

    [Fact]
    public async Task Limits_CanBeCombined()
    {
        var cache = new PlatformRequestCache(new() { MaxRequests = 3, MaxAge = TimeSpan.FromMinutes(5), MaxBytes = 20 });
        await SetAsync(cache, "a", "1");
        await SetAsync(cache, "b", "1");
        await SetAsync(cache, "c", "1");
        await SetAsync(cache, "d", "1");
        Assert.Equal("bcd", await GetKeysAsync(cache));

        _time.Elapsed = TimeSpan.FromMinutes(4);
        await SetAsync(cache, "a", "1234567");
        Assert.Equal("ad", await GetKeysAsync(cache));

        _time.Elapsed = TimeSpan.FromMinutes(6);
        Assert.Equal("a", await GetKeysAsync(cache));
    }

    [Fact]
    public async Task ConcurrentUse_KeepsTheLimits()
    {
        var cache = new PlatformRequestCache(new() { MaxRequests = 10 });

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(
            async () =>
            {
                for (var i = 0; i < 1000; i++)
                {
                    await SetAsync(cache, $"{i % 50}", "1");
                    await cache.GetAsync($"{i % 7}", _time, Token);
                }
            },
            Token)));

        var kept = 0;
        for (var i = 0; i < 50; i++)
            kept += await cache.GetAsync($"{i}", _time, Token) is null ? 0 : 1;
        Assert.Equal(10, kept);
    }

    [Fact]
    public void Limits_MustBePositive()
    {
        Assert.Throws<ArgumentException>(() => new PlatformRequestCache(new() { MaxRequests = 0 }));
        Assert.Throws<ArgumentException>(() => new PlatformRequestCache(new() { MaxAge = TimeSpan.Zero }));
        Assert.Throws<ArgumentException>(() => new PlatformRequestCache(new() { MaxBytes = 0 }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Age_FollowsTheClockOfThePlatform(bool gitHub)
    {
        const string repository = """{"full_name":"o/p","html_url":"https://github.com/o/p"}""";
        const string project = """{"name":"p"}""";
        var server = new StubServer()
            .On("GET /repos/o/p", repository)
            .On("GET /repos/o/p", repository)
            .On("GET /o/_apis/projects/p?api-version=7.1", project)
            .On("GET /o/_apis/projects/p?api-version=7.1", project);
        var cache = new PlatformRequestCache(new() { MaxAge = TimeSpan.FromMinutes(5) });
        IPlatform platform = gitHub
            ? new GitHubPlatform(new() { Cache = cache, TimeProvider = _time }, server.CreateClient)
            : new AzureDevOpsPlatform(new() { Cache = cache, TimeProvider = _time }, server.CreateClient);

        await platform.GetWorkspaceAsync("o/p", Token);
        await platform.GetWorkspaceAsync("o/p", Token);
        Assert.Single(server.Requests);

        _time.Elapsed = TimeSpan.FromMinutes(6);
        await platform.GetWorkspaceAsync("o/p", Token);
        Assert.Equal(2, server.Requests.Count);
    }

    private sealed class StubTimeProvider : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;
    }
}
