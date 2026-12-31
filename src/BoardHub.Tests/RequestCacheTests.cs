using BoardHub.AzureDevOps;
using BoardHub.Core;
using BoardHub.GitHub;
using System.Collections.Concurrent;
using System.Net;

namespace BoardHub.Tests;

public class RequestCacheTests
{
    private const string Repository = """{"full_name":"o/r","name":"r","html_url":"https://github.com/o/r"}""";

    private readonly StubServer _server = new();

    private readonly DictionaryCache _cache = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Issue(int number) => $$"""
        {"number":{{number}},"repository_url":"https://api.github.com/repos/o/r","html_url":"https://github.com/o/r/issues/{{number}}",
         "title":"t","state":"open","created_at":"2026-01-02T03:04:05Z","updated_at":"2026-01-02T03:04:05Z"}
        """;

    // A new platform every time, so that only the cache can hold on to anything.
    private Task<IWorkspace?> GetRepositoryAsync() =>
        new GitHubPlatform(
            new() { Authentication = new GitHubPatAuthentication("secret"), Cache = _cache },
            _server.CreateClient).GetWorkspaceAsync("o/r", Token);

    private Task<IWorkspace?> GetProjectAsync() =>
        new AzureDevOpsPlatform(
            new() { Authentication = new AzureDevOpsPatAuthentication("secret"), Cache = _cache },
            _server.CreateClient).GetWorkspaceAsync("o/p", Token);

    [Fact]
    public async Task AllPages_AreSentOnce()
    {
        _server
            .On("GET /repos/o/r", Repository)
            .On(
                "GET /repos/o/r/issues?state=open&per_page=100",
                $"[{Issue(2)}]",
                link: "<https://api.github.com/repositories/1/issues?page=2>; rel=\"next\"")
            .On("GET /repositories/1/issues?page=2", $"[{Issue(1)}]");

        for (var i = 0; i < 2; i++)
        {
            var workspace = (await GetRepositoryAsync())!;
            var items = await workspace.GetWorkItemsAsync(WorkItemState.Open, Token).ToListAsync(Token);
            Assert.Equal(["2", "1"], items.Select(item => item.Id));
        }

        Assert.Equal(3, _server.Requests.Count);
        Assert.DoesNotContain(_cache.Entries, entry => entry.Key.Contains("secret") || entry.Value.Contains("secret"));
    }

    [Fact]
    public async Task Queries_AreDistinguishedByBody()
    {
        const string query = "POST /o/p/_apis/wit/wiql?$top=200&api-version=7.1";
        _server
            .On("GET /o/_apis/projects/p?api-version=7.1", """{"name":"p"}""")
            .On("GET /o/p/_apis/wit/workitemtypes?api-version=7.1", """
                {"value":[{"name":"Bug","states":[{"name":"New","category":"Proposed"},{"name":"Done","category":"Completed"}]}]}
                """)
            .On(query, """{"workItems":[{"id":1}]}""")
            .On(query, """{"workItems":[]}""")
            .On("POST /o/_apis/wit/workitemsbatch?api-version=7.1", """
                {"value":[{"id":1,"fields":{"System.TeamProject":"p","System.WorkItemType":"Bug","System.State":"Done"}}]}
                """);

        for (var i = 0; i < 2; i++)
        {
            var workspace = (await GetProjectAsync())!;
            Assert.Single(await workspace.GetWorkItemsAsync(WorkItemState.Closed, Token).ToListAsync(Token));
            Assert.Empty(await workspace.GetWorkItemsAsync(WorkItemState.Open, Token).ToListAsync(Token));
        }

        Assert.Equal(5, _server.Requests.Count);
    }

    [Fact]
    public async Task MissingResources_AreNotCached()
    {
        _server.On("GET /repos/o/r", "{}", HttpStatusCode.NotFound).On("GET /repos/o/r", Repository);

        Assert.Null(await GetRepositoryAsync());
        Assert.NotNull(await GetRepositoryAsync());
    }

    [Theory]
    [InlineData("""{"message":"Oops"}""", HttpStatusCode.InternalServerError, "application/json")]
    [InlineData("<html>", HttpStatusCode.OK, "text/html")]
    [InlineData("{", HttpStatusCode.OK, "application/json")]
    public async Task Failures_AreNotCached(string body, HttpStatusCode status, string type)
    {
        _server.On("GET /repos/o/r", body, status, type: type).On("GET /repos/o/r", Repository);

        await Assert.ThrowsAsync<PlatformException>(GetRepositoryAsync);
        Assert.NotNull(await GetRepositoryAsync());
    }

    [Fact]
    public async Task GraphQLFailures_AreNotCached()
    {
        _server
            .On("GET /repos/o/r", Repository)
            .On("GET /repos/o/r/issues/1", Issue(1))
            .On("POST /graphql", """{"data":null,"errors":[{"message":"Rate limited"}]}""")
            .On("POST /graphql", """{"data":{"repository":{"issue":{"closedByPullRequestsReferences":{"nodes":[]}}}}}""");
        var item = (await (await GetRepositoryAsync())!.GetWorkItemAsync("1", Token))!;

        await Assert.ThrowsAsync<PlatformException>(async () => await item.GetPullRequestsAsync(PullRequestRelationships.Closes, Token).ToListAsync(Token));
        Assert.Empty(await item.GetPullRequestsAsync(PullRequestRelationships.Closes, Token).ToListAsync(Token));
        Assert.Empty(await item.GetPullRequestsAsync(PullRequestRelationships.Closes, Token).ToListAsync(Token));

        Assert.Equal(4, _server.Requests.Count);
    }

    private sealed class DictionaryCache : IPlatformRequestCache
    {
        public ConcurrentDictionary<string, string> Entries { get; } = new();

        public Task<string?> GetAsync(string key, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.TryGetValue(key, out var response) ? response : null);

        public Task SetAsync(string key, string response, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            Entries[key] = response;
            return Task.CompletedTask;
        }
    }
}
