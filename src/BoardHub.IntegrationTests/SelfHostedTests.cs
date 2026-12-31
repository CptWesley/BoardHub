using System.Net;

namespace BoardHub.IntegrationTests;

/// <summary>
/// What every platform must do on a server with the <see cref="Scenario"/>. Derived classes add the tests for what only their
/// vendor has.
/// </summary>
/// <typeparam name="TServer">The server, which all tests of a class share.</typeparam>
public abstract class SelfHostedTests<TServer>(TServer server) : IClassFixture<TServer>
    where TServer : SelfHostedServer
{
    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    protected TServer Server => server;

    protected Scenario Scenario => server.Scenario;

    protected async Task<IWorkspace> GetWorkspaceAsync(IPlatformRequestCache? cache = null) =>
        Found(await server.CreatePlatform(Scenario.Token, cache).GetWorkspaceAsync(Scenario.WorkspacePath, Token));

    protected async Task<IWorkItem> GetWorkItemAsync(string id) =>
        Found(await (await GetWorkspaceAsync()).GetWorkItemAsync(id, Token));

    protected async Task<IPullRequest> GetPullRequestAsync(string id) =>
        Found(await (await GetWorkspaceAsync()).GetPullRequestAsync(id, Token));

    /// <summary>Describes linked items as "id: relationships", so that tests can compare them at once.</summary>
    protected static async Task<List<string>> DescribeAsync(IAsyncEnumerable<LinkedWorkItem> links) =>
        await links.Select(link => $"{link.WorkItem.Id}: {link.Relationships}").ToListAsync(Token);

    protected static T Found<T>(T? value)
        where T : class
    {
        Assert.NotNull(value);
        return value;
    }

    [Fact]
    public async Task Workspace_IsRead()
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Equal(Scenario.WorkspacePath, workspace.Path);
        Assert.Equal(Scenario.ProjectName, workspace.Name);
        Assert.Equal(Scenario.ProjectDescription, workspace.Description);
        Assert.Equal(new Uri(server.BaseAddress, Scenario.WorkspacePath), workspace.Url);
    }

    [Fact]
    public async Task Missing_IsNull()
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Null(await server.CreatePlatform(Scenario.Token).GetWorkspaceAsync($"{Scenario.WorkspacePath}-missing", Token));
        Assert.Null(await workspace.GetWorkItemAsync("999999", Token));
        Assert.Null(await workspace.GetPullRequestAsync("999999", Token));
        Assert.Empty(await workspace.GetPullRequestsByCommitAsync(new string('0', 40), Token).ToListAsync(Token));
        Assert.Empty(await workspace.GetWorkItemsByCommitAsync(new string('0', 40), Token).ToListAsync(Token));
    }

    [Fact]
    public async Task PrivateWorkspace_IsHiddenFromAnonymousUsers() =>
        Assert.Null(await server.CreatePlatform(token: null).GetWorkspaceAsync(Scenario.WorkspacePath, Token));

    [Fact]
    public async Task InvalidToken_IsReported()
    {
        var platform = server.CreatePlatform("invalid");

        var exception = await Assert.ThrowsAsync<PlatformException>(() => platform.GetWorkspaceAsync(Scenario.WorkspacePath, Token));

        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
    }

    [Fact]
    public async Task OpenWorkItem_IsRead()
    {
        var item = await GetWorkItemAsync(Scenario.OpenItem);

        Assert.Equal(Scenario.OpenItem, item.Id);
        Assert.Equal(Scenario.WorkspacePath, item.WorkspacePath);
        Assert.Equal(Scenario.OpenItemTitle, item.Title);
        Assert.Equal(Scenario.OpenItemDescription, item.Description);
        Assert.Equal(Scenario.Username, item.Author);
        Assert.Equal([Scenario.Username], item.Assignees);
        Assert.Equal([Scenario.Label], item.Labels);
        Assert.Equal(Scenario.Milestone, item.Iteration);
        Assert.Equal(WorkItemState.Open, item.State);
        Assert.Equal(WorkItemKind.Issue, item.Kind);
        Assert.Null(item.ClosedAt);
        Assert.True(server.BaseAddress.IsBaseOf(item.Url));
        AssertRecent(item.CreatedAt);
        AssertRecent(item.UpdatedAt);
    }

    [Fact]
    public async Task ClosedWorkItem_IsRead()
    {
        var item = await GetWorkItemAsync(Scenario.ClosedItem);

        Assert.Equal(Scenario.ClosedItemTitle, item.Title);
        Assert.Equal(WorkItemState.Closed, item.State);
        Assert.Empty(item.Labels);
        Assert.Empty(item.Assignees);
        Assert.Null(item.Iteration);
        AssertRecent(Assert.NotNull(item.ClosedAt));
    }

    [Fact]
    public async Task WorkItems_FollowPages()
    {
        var workspace = await GetWorkspaceAsync();

        var items = await workspace.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token);

        Assert.Equal(Scenario.FillerCount, items.Count(item => item.Title == Scenario.FillerTitle));
        Assert.Single(items, item => item.Id == Scenario.OpenItem);
        Assert.Single(items, item => item.Id == Scenario.ClosedItem);
        Assert.DoesNotContain(items, item => item.Title.EndsWith(Scenario.OpenPullTitle, StringComparison.Ordinal));
        Assert.Distinct(items.Select(item => item.Id));
    }

    [Fact]
    public async Task WorkItems_CanBeFilteredByState()
    {
        var workspace = await GetWorkspaceAsync();

        var open = await workspace.GetWorkItemsAsync(WorkItemState.Open, Token).ToListAsync(Token);
        var closed = await workspace.GetWorkItemsAsync(WorkItemState.Closed, Token).ToListAsync(Token);

        Assert.Contains(open, item => item.Id == Scenario.OpenItem);
        Assert.All(open, item => Assert.Equal(WorkItemState.Open, item.State));
        Assert.Equal([Scenario.ClosedItem], closed.Select(item => item.Id));
    }

    [Fact]
    public async Task WorkItems_CanBeSearched()
    {
        var workspace = await GetWorkspaceAsync();

        var open = await workspace.SearchWorkItemsAsync(Scenario.OpenItemSearch, cancellationToken: Token).ToListAsync(Token);
        var closed = await workspace.SearchWorkItemsAsync(Scenario.OpenItemSearch, WorkItemState.Closed, Token).ToListAsync(Token);

        Assert.Equal([Scenario.OpenItem], open.Select(item => item.Id));
        Assert.Empty(closed);
    }

    [Fact]
    public async Task WorkItemDiscussions_AreRead()
    {
        var item = await GetWorkItemAsync(Scenario.OpenItem);

        var discussion = Assert.Single(await item.GetDiscussionsAsync(Token).ToListAsync(Token));

        var comment = Assert.Single(discussion.Comments);
        Assert.Equal(Scenario.ItemComment, comment.Content);
        Assert.Equal(Scenario.Username, comment.Author);
        AssertRecent(comment.Timestamp);
        Assert.Null(discussion.FilePath);
        Assert.Null(discussion.Line);
    }

    [Fact]
    public async Task OpenPullRequest_IsRead()
    {
        var pull = await GetPullRequestAsync(Scenario.OpenPull);

        Assert.Equal(Scenario.OpenPull, pull.Id);
        Assert.Equal(Scenario.WorkspacePath, pull.WorkspacePath);
        Assert.Equal(Scenario.ProjectName, pull.Repository);
        Assert.EndsWith(Scenario.OpenPullTitle, pull.Title, StringComparison.Ordinal);
        Assert.Equal(Scenario.Username, pull.Author);
        Assert.Equal([Scenario.Label], pull.Labels);
        Assert.Equal(Scenario.OpenPullBranch, pull.SourceBranch);
        Assert.Equal(Scenario.TargetBranch, pull.TargetBranch);
        Assert.Equal(PullRequestState.Open, pull.State);
        Assert.True(pull.IsDraft);
        Assert.Null(pull.ClosedAt);
        Assert.Null(pull.MergeCommitHash);
        Assert.True(server.BaseAddress.IsBaseOf(pull.Url));
        AssertRecent(pull.CreatedAt);
    }

    [Fact]
    public async Task MergedPullRequest_IsRead()
    {
        var pull = await GetPullRequestAsync(Scenario.MergedPull);

        Assert.Equal(Scenario.MergedPullTitle, pull.Title);
        Assert.Equal(PullRequestState.Merged, pull.State);
        Assert.Equal(Scenario.MergeCommitHash, pull.MergeCommitHash);
        Assert.False(pull.IsDraft);
        AssertRecent(Assert.NotNull(pull.ClosedAt));
    }

    [Fact]
    public async Task PullRequests_CanBeFilteredByState()
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Equal(2, await workspace.GetPullRequestsAsync(cancellationToken: Token).CountAsync(Token));
        Assert.Equal([Scenario.OpenPull], await GetIdsAsync(PullRequestState.Open));
        Assert.Equal([Scenario.MergedPull], await GetIdsAsync(PullRequestState.Merged));
        Assert.Empty(await GetIdsAsync(PullRequestState.Closed));

        async Task<List<string>> GetIdsAsync(PullRequestState state) =>
            await workspace.GetPullRequestsAsync(state, Token).Select(pull => pull.Id).ToListAsync(Token);
    }

    [Fact]
    public async Task PullRequests_CanBeFoundByBranchAndCommit()
    {
        var workspace = await GetWorkspaceAsync();

        var byBranch = await workspace.GetPullRequestsBySourceBranchAsync(Scenario.OpenPullBranch, cancellationToken: Token).ToListAsync(Token);
        var byCommit = await workspace.GetPullRequestsByCommitAsync(Scenario.CommitHash, Token).ToListAsync(Token);

        Assert.Equal([Scenario.OpenPull], byBranch.Select(pull => pull.Id));
        Assert.Equal([Scenario.OpenPull], byCommit.Select(pull => pull.Id));
    }

    [Fact]
    public async Task PullRequestDiscussions_AreRead()
    {
        var pull = await GetPullRequestAsync(Scenario.OpenPull);

        var discussion = Assert.Single(await pull.GetDiscussionsAsync(Token).ToListAsync(Token));

        Assert.Equal(Scenario.PullComment, Assert.Single(discussion.Comments).Content);
        Assert.Equal(Scenario.FileName, discussion.FilePath);
        Assert.Equal(Scenario.CommentedLine, discussion.Line);
        Assert.True(discussion.IsResolved);
    }

    [Fact]
    public async Task WorkItemsAndPullRequests_AreLinked()
    {
        var item = await GetWorkItemAsync(Scenario.OpenItem);
        var pull = await GetPullRequestAsync(Scenario.OpenPull);
        var workspace = await GetWorkspaceAsync();

        var pullOfItem = Assert.Single(await item.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token));
        var itemOfPull = Assert.Single(await pull.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token));
        var itemsOfCommit = await workspace.GetWorkItemsByCommitAsync(Scenario.CommitHash, Token).ToListAsync(Token);

        const PullRequestRelationships expected = PullRequestRelationships.Closes | PullRequestRelationships.Mentions;
        Assert.Equal((Scenario.OpenPull, expected), (pullOfItem.PullRequest.Id, pullOfItem.Relationships));
        Assert.Equal((Scenario.OpenItem, expected), (itemOfPull.WorkItem.Id, itemOfPull.Relationships));
        Assert.Equal([Scenario.OpenItem], itemsOfCommit.Select(found => found.Id));
    }

    [Fact]
    public async Task Mentions_AreReadFromBothSides()
    {
        var mentioned = await GetWorkItemAsync(Scenario.OpenItem);
        var mentioning = await GetWorkItemAsync(Scenario.RelatedItem);

        Assert.Equal(
            [$"{Scenario.RelatedItem}: Mentioning"], await DescribeAsync(mentioned.GetLinkedWorkItemsAsync(WorkItemRelationships.Mentioning, Token)));
        Assert.Equal(
            [$"{Scenario.OpenItem}: Mentioned"], await DescribeAsync(mentioning.GetLinkedWorkItemsAsync(WorkItemRelationships.Mentioned, Token)));
    }

    [Fact]
    public async Task Cache_AnswersRepeatedRequests()
    {
        var cache = new RecordingCache();
        var first = await ReadAsync();
        var (hits, stored) = (cache.Hits, cache.Stored);

        var second = await ReadAsync();

        Assert.Equal(first, second);
        Assert.Equal(0, hits);
        Assert.NotEqual(0, stored);
        Assert.Equal(stored, cache.Hits);
        Assert.Equal(stored, cache.Stored);

        // Reads one page after another, so that no request is sent twice within a round.
        async Task<List<string>> ReadAsync()
        {
            var workspace = await GetWorkspaceAsync(cache);
            var items = await workspace.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token);
            var pulls = await workspace.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token);
            return [.. items.Select(item => item.Url.AbsoluteUri), .. pulls.Select(pull => pull.Url.AbsoluteUri)];
        }
    }

    private static void AssertRecent(DateTime time)
    {
        Assert.Equal(DateTimeKind.Utc, time.Kind);

        // The clock of a container can differ from that of the host.
        Assert.Equal(TimeProvider.System.GetUtcNow().UtcDateTime, time, TimeSpan.FromDays(1));
    }

    private sealed class RecordingCache : IPlatformRequestCache
    {
        private readonly PlatformRequestCache _cache = new();

        public int Hits { get; private set; }

        public int Stored { get; private set; }

        public async Task<string?> GetAsync(string key, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            var response = await _cache.GetAsync(key, timeProvider, cancellationToken);
            if (response is not null)
                Hits++;
            return response;
        }

        public Task SetAsync(string key, string response, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            Stored++;
            return _cache.SetAsync(key, response, timeProvider, cancellationToken);
        }
    }
}
