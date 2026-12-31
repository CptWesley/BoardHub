using BoardHub.Core;
using BoardHub.GitLab;
using System.Net;

namespace BoardHub.Tests;

public class GitLabTests
{
    private const string Project = """
        {"id":7,"name":"My Project","path":"p","path_with_namespace":"g/s/p","description":null,"web_url":"https://gitlab.com/g/s/p"}
        """;

    private const string Hash = "0123456789abcdef0123456789abcdef01234567";
    private const string GraphQL = "POST /api/graphql";
    private const string NotFound = """{"message":"404 Not Found"}""";

    private const WorkItemRelationships Hierarchy = WorkItemRelationships.Parent | WorkItemRelationships.Child;

    private const WorkItemRelationships LinkTypes =
        WorkItemRelationships.Blocker | WorkItemRelationships.Blocked | WorkItemRelationships.Related;

    private readonly StubServer _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Item(int number, string extra = "", string path = "g/s/p") => $$"""
        {"iid":"{{number}}","webUrl":"https://gitlab.com/{{path}}/-/work_items/{{number}}","title":"t{{number}}","state":"OPEN","author":null,
         "workItemType":{"name":"Issue"},"namespace":{"fullPath":"{{path}}"},"createdAt":"2026-01-02T03:04:05Z","updatedAt":"2026-01-02T03:04:05Z",
         "features":{"labels":{"labels":{"nodes":[{"title":"l"}]} },"assignees":{"assignees":{"nodes":[{"username":"a"}]} },"milestone":null}{{extra}}}
        """;

    private static string Pull(int number, string extra = "", string path = "g/s/p") => $$"""
        {"iid":{{number}},"web_url":"https://gitlab.com/{{path}}/-/merge_requests/{{number}}","title":"m","state":"opened","draft":false,
         "labels":["l"],"source_branch":"topic","target_branch":"main","created_at":"2026-01-02T03:04:05.000Z",
         "references":{"full":"{{path}}!{{number}}"}{{extra}}}
        """;

    private static string WorkItemData(string item) => $$"""{"data":{"namespace":{"workItem":{{item}} } } }""";

    private static string FeatureData(string feature) => WorkItemData($"{{\"features\":{{{feature}}}}}");

    private static string Note(string body, bool isSystem = true) =>
        $$"""{"body":"{{body}}","createdAt":"2026-01-02T03:04:05Z","system":{{(isSystem ? "true" : "false")}}}""";

    private static string Discussions(params string[] notes) =>
        $"\"discussions\":{{\"nodes\":[{{\"notes\":{{\"nodes\":[{string.Join(",", notes)}]}}}}]}}";

    private static string Notes(params string[] notes) => FeatureData($"\"notes\":{{{Discussions(notes)}}}");

    private static string ListData(string items, string? cursor = null) => $$"""
        {"data":{"project":{"workItems":{"pageInfo":{"hasNextPage":{{(cursor is null ? "false" : "true")}},"endCursor":"{{cursor}}"},"nodes":[{{items}}]} } } }
        """;

    private static string Describe(IWorkspaceItem item) => $"{item.WorkspacePath} {item.Id}";

    private GitLabPlatform CreatePlatform(IPlatformRequestCache? cache = null) =>
        new(new() { Authentication = new GitLabPatAuthentication("secret"), Cache = cache }, _server.CreateClient);

    private async Task<IWorkspace> GetWorkspaceAsync(IPlatformRequestCache? cache = null)
    {
        _server.On("GET /api/v4/projects/g%2Fs%2Fp", Project);
        return (await CreatePlatform(cache).GetWorkspaceAsync("g/s/p", Token))!;
    }

    private async Task<IWorkItem> GetWorkItemAsync(string item)
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(GraphQL, WorkItemData(item));
        return (await workspace.GetWorkItemAsync("1", Token))!;
    }

    private async Task<IPullRequest> GetPullRequestAsync(string pull)
    {
        var workspace = await GetWorkspaceAsync();
        _server.On("GET /api/v4/projects/g%2Fs%2Fp/merge_requests/1", pull);
        return (await workspace.GetPullRequestAsync("1", Token))!;
    }

    [Fact]
    public async Task Workspace_CanBeInSubgroups()
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Equal("g/s/p", workspace.Path);
        Assert.Equal("p", workspace.Name);
        Assert.Equal("https://gitlab.com/g/s/p", workspace.Url.AbsoluteUri);
    }

    [Fact]
    public async Task WorkItems_FollowPages()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On(GraphQL, ListData($"{Item(3, ",\"workItemType\":{\"name\":\"Task\"}")},null", cursor: "next"))
            .On(GraphQL, ListData(Item(1)));

        var items = await workspace.GetWorkItemsAsync(WorkItemState.Open, Token).ToListAsync(Token);

        Assert.Equal(["3", "1"], items.Select(item => item.Id));
        Assert.Equal([WorkItemKind.Task, WorkItemKind.Issue], items.Select(item => item.Kind));
        Assert.EndsWith("\"variables\":{\"path\":\"g/s/p\",\"state\":\"opened\",\"search\":null,\"after\":null}}", _server.Requests[1].Body);
        Assert.EndsWith("\"variables\":{\"path\":\"g/s/p\",\"state\":\"opened\",\"search\":null,\"after\":\"next\"}}", _server.Requests[2].Body);
        Assert.All(_server.Requests, request => Assert.Equal("Bearer secret", request.Authorization));
    }

    [Fact]
    public async Task WorkItemFields_AreRead()
    {
        var item = await GetWorkItemAsync(Item(1, """
            ,"state":"CLOSED","closedAt":"2026-01-03T00:00:00Z","description":"d","author":{"username":"u"},
            "features":{"labels":null,"milestone":{"milestone":{"title":"v1"}}}
            """));

        Assert.Equal(WorkItemState.Closed, item.State);
        Assert.Equal("closed", item.StateName);
        Assert.Equal(new DateTime(2026, 01, 03, 00, 00, 00, DateTimeKind.Utc), item.ClosedAt);
        Assert.Equal(DateTimeKind.Utc, item.CreatedAt.Kind);
        Assert.Equal("d", item.Description);
        Assert.Equal("u", item.Author);
        Assert.Equal("v1", item.Iteration);
        Assert.Empty(item.Labels);
        Assert.Empty(item.Assignees);
    }

    [Fact]
    public async Task WorkItemFields_CanBeMissing()
    {
        var item = await GetWorkItemAsync(Item(1));

        Assert.Equal("ghost", item.Author);
        Assert.Null(item.ClosedAt);
        Assert.Null(item.Iteration);
        Assert.Equal(["l"], item.Labels);
        Assert.Equal(["a"], item.Assignees);
    }

    [Fact]
    public async Task Search_SendsTheWords()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(GraphQL, ListData(Item(1)));

        Assert.Single(await workspace.SearchWorkItemsAsync("\"login  timeout\" -", WorkItemState.Closed, Token).ToListAsync(Token));

        Assert.Contains("\"state\":\"closed\",\"search\":\"login timeout\"", _server.Requests[1].Body);
        Assert.Throws<ArgumentException>(() => workspace.SearchWorkItemsAsync("\"", cancellationToken: Token));
    }

    [Fact]
    public async Task Hierarchy_ReachesEpicsOfGroups()
    {
        var item = await GetWorkItemAsync(Item(1));
        var epic = Item(5, ",\"workItemType\":{\"name\":\"Epic\"}", path: "g");
        _server
            .On(GraphQL, FeatureData($"\"hierarchy\":{{\"parent\":{epic}}}"))
            .On(GraphQL, FeatureData($"\"hierarchy\":{{\"children\":{{\"nodes\":[{Item(1)},{Item(2, path: "other/p")}]}}}}"))
            .On(GraphQL, FeatureData("\"hierarchy\":{\"parent\":null}"));

        var parent = Assert.Single(await item.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token).ToListAsync(Token)).WorkItem;

        Assert.Equal("g 5", Describe(parent));
        Assert.Equal(WorkItemKind.Epic, parent.Kind);
        Assert.Equal(
            ["g/s/p 1: Child", "other/p 2: Child"],
            await parent.GetLinkedWorkItemsAsync(WorkItemRelationships.Child, Token).DescribeAsync());
        Assert.Contains("\"variables\":{\"path\":\"g\",\"number\":\"5\",", _server.Requests[3].Body);
        Assert.Empty(await parent.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token).ToListAsync(Token));
    }

    [Fact]
    public async Task LinkedItems_LeaveOutUnreadableOnes()
    {
        static string Link(string type, string item) => $$"""{"linkType":"{{type}}","workItem":{{item}}}""";
        var item = await GetWorkItemAsync(Item(1));
        _server.On(GraphQL, FeatureData(
            $"\"linkedItems\":{{\"linkedItems\":{{\"nodes\":[{Link("relates_to", Item(2))},{Link("blocks", "null")},{Link("blocks", Item(3, path: "other/p"))},{Link("is_blocked_by", Item(4))}]}}}}"));

        Assert.Equal(
            ["g/s/p 2: Related", "other/p 3: Blocked", "g/s/p 4: Blocker"],
            await item.GetLinkedWorkItemsAsync(LinkTypes, Token).DescribeAsync());
    }

    [Fact]
    public async Task LinkedWorkItems_ComeFromNotes()
    {
        const string closed = ",\"state\":\"CLOSED\"";
        var item = await GetWorkItemAsync(Item(1, closed + ",\"description\":\"like #2, !3 and `#90`\""));
        _server
            .On(GraphQL, Notes(
                Note("mentioned in issue #2"),
                Note("mentioned in epic &4"),
                Note("mentioned in merge request !5"),
                Note("mentioned in commit 0123456789"),
                Note("marked this issue as a duplicate of other/p#6"),
                Note("marked #7 as a duplicate of this issue"),
                Note("marked #8 as a duplicate of this issue"),
                Note("moved from old#9"),
                Note("changed due date, see #91"),
                Note("see g/s/p#2", isSystem: false)))
            .On(GraphQL, WorkItemData(Item(7, closed)))
            .On(GraphQL, WorkItemData(Item(8)))
            .On(GraphQL, WorkItemData(Item(2)))
            .On(GraphQL, WorkItemData(Item(4, path: "g/s")))
            .On(GraphQL, WorkItemData("null"))
            .On(GraphQL, WorkItemData(Item(9, path: "g/s/old")));

        var links = await item.GetLinkedWorkItemsAsync(~(Hierarchy | LinkTypes), Token).DescribeAsync();

        Assert.Equal(["g/s/p 2: Mentioning, Mentioned", "g/s 4: Mentioning", "g/s/p 7: Duplicate", "g/s/old 9: MoveSource"], links);
        Assert.Contains("\"variables\":{\"path\":\"g/s\",\"number\":\"4\"}", _server.Requests[6].Body);
        Assert.Contains("\"variables\":{\"path\":\"other/p\",\"number\":\"6\"}", _server.Requests[7].Body);
    }

    [Fact]
    public async Task WorkItemPullRequests_AreTheReadableOnes()
    {
        var item = await GetWorkItemAsync(Item(1, ",\"description\":\"broken by other/p!2\""));
        _server
            .On(GraphQL, FeatureData("""
                "development":{"closingMergeRequests":{"nodes":[
                  {"mergeRequest":{"iid":"5","project":{"fullPath":"g/s/p"}}},{"mergeRequest":null},
                  {"mergeRequest":{"iid":"9","project":{"fullPath":"g/s/p"}}}]}}
                """))
            .On(GraphQL, FeatureData("""
                "development":{"relatedMergeRequests":{"nodes":[{"iid":"5","project":{"fullPath":"g/s/p"}},null]}}
                """))
            .On(GraphQL, Notes(Note("mentioned in merge request !5")))
            .On("GET /api/v4/projects/g%2Fs%2Fp/merge_requests/5", Pull(5))
            .On("GET /api/v4/projects/g%2Fs%2Fp/merge_requests/9", NotFound, HttpStatusCode.NotFound)
            .On("GET /api/v4/projects/other%2Fp/merge_requests/2", Pull(2, ",\"created_at\":\"2026-02-01T00:00:00Z\"", "other/p"));

        Assert.Equal(
            ["other/p 2: MentionedBy", "g/s/p 5: Closes, Mentions"],
            await item.GetPullRequestsAsync(cancellationToken: Token).DescribeAsync());
    }

    [Theory]
    [InlineData("#1, GL-2 (p2#3) x/y/z#4 !5 z!6 &7 g#8", false, "g/s/p 1|g/s/p 2|g/s/p2 3|x/y/z 4|g/s/p 5!|g/s/z 6!|g/s 7|g/s/g 8")]
    [InlineData("#1 p2#3 &7 top/sub&8", true, "g/s/p 1|g/s/p/p2 3|g/s/p 7|top/sub 8")]
    [InlineData("https://gitlab.com/a/b/-/issues/1 https://gitlab.com/groups/g/-/epics/2 https://gitlab.com/a/b/-/merge_requests/3", false, "a/b 1|g 2|a/b 3!")]
    [InlineData("https://git.example/a/b/-/issues/1 [text](#2) &#39; #5a a/#6", false, "")]
    public void References_FollowTheSyntaxOfGitLab(string text, bool isGroup, string expected)
    {
        var references = GitLabLinks.FindReferences(text, "g/s/p", isGroup, new Uri("https://gitlab.com/"));

        Assert.Equal(
            expected,
            string.Join("|", references.Select(reference => $"{reference.WorkspacePath} {reference.Id}{(reference.IsPullRequest ? "!" : string.Empty)}")));
    }

    [Fact]
    public async Task PullRequestWorkItems_AreTheIssuesItCloses()
    {
        var pull = await GetPullRequestAsync(Pull(1));
        _server
            .On(
                "GET /api/v4/projects/g%2Fs%2Fp/merge_requests/1/closes_issues?per_page=100",
                """[{"id":"JIRA-1","title":"external"},{"id":70,"iid":3,"web_url":"https://gitlab.com/other/p/-/work_items/3"}]""")
            .On(
                "GET /api/v4/projects/g%2Fs%2Fp/merge_requests/1/related_issues?per_page=100",
                """[{"id":70,"iid":3,"web_url":"https://gitlab.com/other/p/-/work_items/3"}]""")
            .On(GraphQL, $"{{\"data\":{{\"project\":{{\"mergeRequest\":{{{Discussions(Note("mentioned in issue other/p#3"), Note("mentioned in merge request !4"))}}}}}}}}}")
            .On(GraphQL, WorkItemData(Item(3, path: "other/p")));

        Assert.Equal(
            ["other/p 3: Closes, Mentions, MentionedBy"],
            await pull.GetWorkItemsAsync(cancellationToken: Token).DescribeAsync());
        Assert.EndsWith("\"variables\":{\"path\":\"other/p\",\"number\":\"3\"}}", _server.Requests.Last().Body);
    }

    [Fact]
    public async Task PullRequestFields_AreRead()
    {
        var pull = await GetPullRequestAsync(Pull(1, """
            ,"draft":true,"created_at":"2026-01-02T01:00:00.000+02:00","closed_at":"2026-01-03T00:00:00Z","state":"closed"
            """));

        Assert.Equal("g/s/p", pull.WorkspacePath);
        Assert.Equal("p", pull.Repository);
        Assert.Equal("topic", pull.SourceBranch);
        Assert.Equal("main", pull.TargetBranch);
        Assert.True(pull.IsDraft);
        Assert.Equal(PullRequestState.Closed, pull.State);
        Assert.Equal(new DateTime(2026, 01, 01, 23, 00, 00, DateTimeKind.Utc), pull.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, pull.CreatedAt.Kind);
        Assert.Equal(new DateTime(2026, 01, 03, 00, 00, 00, DateTimeKind.Utc), pull.ClosedAt);
    }

    [Fact]
    public async Task MergeCommit_DependsOnTheMergeMethod()
    {
        const string merged = ",\"state\":\"merged\",\"merged_at\":\"2026-01-03T00:00:00Z\",\"sha\":\"head\"";
        var workspace = await GetWorkspaceAsync();
        _server
            .On(
                "GET /api/v4/projects/7/merge_requests?state=all&per_page=100",
                $"[{Pull(4, merged + ",\"merge_commit_sha\":\"merge\",\"squash_commit_sha\":\"squash\"")},{Pull(3, merged + ",\"squash_commit_sha\":\"squash\"")}]",
                link: "<https://gitlab.com/api/v4/projects/7/merge_requests?page=2>; rel=\"next\"")
            .On("GET /api/v4/projects/7/merge_requests?page=2", $"[{Pull(2, merged)},{Pull(1, ",\"sha\":\"head\"")}]");

        var pulls = await workspace.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token);

        Assert.Equal(["merge", "squash", "head", null], pulls.Select(pull => pull.MergeCommitHash));
        Assert.NotNull(pulls[0].ClosedAt);
    }

    [Theory]
    [InlineData(PullRequestState.Open, "opened")]
    [InlineData(PullRequestState.Merged, "merged")]
    [InlineData(PullRequestState.Closed, "closed")]
    public async Task PullRequestsBySourceBranch_AreFilteredByGitLab(PullRequestState state, string name)
    {
        var workspace = await GetWorkspaceAsync();
        _server.On($"GET /api/v4/projects/7/merge_requests?state={name}&source_branch=feature%2Fa%26b&per_page=100", $"[{Pull(3)}]");

        Assert.Single(await workspace.GetPullRequestsBySourceBranchAsync("feature/a&b", state, Token).ToListAsync(Token));
        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsBySourceBranchAsync(string.Empty, cancellationToken: Token));
    }

    [Fact]
    public async Task PullRequestsByCommit_AreNewestFirst()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On(
                $"GET /api/v4/projects/7/repository/commits/{Hash}/merge_requests?per_page=100",
                $"[{Pull(1)},{Pull(2, ",\"created_at\":\"2026-02-01T00:00:00Z\"")}]")
            .On("GET /api/v4/projects/7/repository/commits/0123abc/merge_requests?per_page=100", NotFound, HttpStatusCode.NotFound);

        var pulls = await workspace.GetPullRequestsByCommitAsync(Hash.ToUpperInvariant(), Token).ToListAsync(Token);

        Assert.Equal(["2", "1"], pulls.Select(pull => pull.Id));
        Assert.Empty(await workspace.GetPullRequestsByCommitAsync("0123abc", Token).ToListAsync(Token));
        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsByCommitAsync("012345", Token));
    }

    [Fact]
    public async Task WorkItemsByCommit_AreTheIssuesTheMessageCloses()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"GET /api/v4/projects/7/repository/commits/{Hash}", """{"message":"Fix login\n\nCloses other/p#4"}""")
            .On(GraphQL, WorkItemData(Item(4, path: "other/p")))
            .On("GET /api/v4/projects/7/repository/commits/0123abc", NotFound, HttpStatusCode.NotFound);

        var item = Assert.Single(await workspace.GetWorkItemsByCommitAsync(Hash, Token).ToListAsync(Token));

        Assert.Equal("other/p 4", Describe(item));
        Assert.Empty(await workspace.GetWorkItemsByCommitAsync("0123abc", Token).ToListAsync(Token));
        Assert.Throws<ArgumentException>(() => workspace.GetWorkItemsByCommitAsync("abc", Token));
    }

    [Theory]
    [InlineData("Fixes #1", "g/s/p 1")]
    [InlineData("closing: #1, #2 and x/y/z#3, see #4", "g/s/p 1|g/s/p 2|x/y/z 3")]
    [InlineData("Resolves issues #1 and #1\nImplements GL-2", "g/s/p 1|g/s/p 2")]
    [InlineData("Closes sibling#1", "g/s/sibling 1")]
    [InlineData("Closes https://git.example/lab/x/y/-/issues/1 and https://git.example/lab/groups/x/-/work_items/2", "x/y 1|x 2")]
    [InlineData("Closes https://git.example/other/x/-/issues/1, https://gitlab.com/x/y/-/issues/2", "")]
    [InlineData("Fix login (#8), prefix #3, related to #4, closes #5x, closes !6", "")]
    public void ClosingReferences_FollowTheDefaultPattern(string message, string expected)
    {
        var references = GitLabLinks.FindClosingReferences(message, "g/s/p", new Uri("https://git.example/lab/"));

        Assert.Equal(expected, string.Join("|", references.Select(reference => $"{reference.WorkspacePath} {reference.Number}")));
    }

    [Fact]
    public async Task PullRequestDiscussions_LeaveOutSystemNotes()
    {
        var pull = await GetPullRequestAsync(Pull(1));
        _server
            .On(GraphQL, """
                {"data":{"project":{"mergeRequest":{"discussions":{"pageInfo":{"hasNextPage":true,"endCursor":"next"},"nodes":[
                  {"resolvable":false,"resolved":false,"notes":{"nodes":[{"body":"added a label","system":true,"createdAt":"2026-01-01T00:00:00Z"}]}},
                  {"resolvable":true,"resolved":true,"notes":{"nodes":[
                    {"body":"question","author":{"username":"u"},"createdAt":"2026-01-02T00:00:00Z","position":{"filePath":"a.cs","newLine":null,"oldLine":5}},
                    {"body":"answer","author":null,"createdAt":"2026-01-03T00:00:00Z"}]}}]}}}}}
                """)
            .On(GraphQL, """
                {"data":{"project":{"mergeRequest":{"discussions":{"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[
                  {"resolvable":false,"resolved":false,"notes":{"nodes":[{"body":"plain","createdAt":"2026-01-04T00:00:00Z"}]}}]}}}}}
                """);

        var discussions = await pull.GetDiscussionsAsync(Token).ToListAsync(Token);

        Assert.Equal(
            ["u: question|ghost: answer", "ghost: plain"],
            discussions.Select(discussion => string.Join("|", discussion.Comments.Select(comment => $"{comment.Author}: {comment.Content}"))));
        Assert.Equal([true, null], discussions.Select(discussion => discussion.IsResolved));
        Assert.Equal("a.cs", discussions[0].FilePath);
        Assert.Equal(5, discussions[0].Line);
        Assert.Null(discussions[1].FilePath);
    }

    [Fact]
    public async Task WorkItemDiscussions_AreRead()
    {
        var item = await GetWorkItemAsync(Item(1));
        _server.On(GraphQL, FeatureData("""
            "notes":{"discussions":{"nodes":[{"resolvable":true,"resolved":false,"notes":{"nodes":[{"body":"b","createdAt":"2026-01-04T00:00:00Z"}]}}]}}
            """));

        var discussion = Assert.Single(await item.GetDiscussionsAsync(Token).ToListAsync(Token));

        Assert.Equal("b", Assert.Single(discussion.Comments).Content);
        Assert.False(discussion.IsResolved);
    }

    [Fact]
    public async Task QueryFailures_AreReportedAndNotCached()
    {
        var workspace = await GetWorkspaceAsync(new PlatformRequestCache());
        _server
            .On(GraphQL, """{"errors":[{"message":"Timeout"}]}""")
            .On(GraphQL, """{"data":{"namespace":{"workItem":null}}}""")
            .On(GraphQL, WorkItemData(Item(1)));

        var exception = await Assert.ThrowsAsync<PlatformException>(() => workspace.GetWorkItemAsync("1", Token));

        Assert.Contains("Timeout", exception.Message);
        Assert.Null(await workspace.GetWorkItemAsync("1", Token));
        Assert.NotNull(await workspace.GetWorkItemAsync("1", Token));
        Assert.NotNull(await workspace.GetWorkItemAsync("1", Token));
        Assert.Equal(4, _server.Requests.Count);
    }

    [Theory]
    [InlineData("https://git.example/lab")]
    [InlineData("https://git.example/lab/")]
    public async Task SelfManagedInstance_CanLiveBelowAPath(string address)
    {
        _server
            .On("GET /lab/api/v4/projects/g%2Fp", """{"id":7,"path":"p","path_with_namespace":"g/p","web_url":"https://git.example/lab/g/p"}""")
            .On("POST /lab/api/graphql", ListData(Item(1)));
        var platform = new GitLabPlatform(new() { BaseAddress = new Uri(address) }, _server.CreateClient);

        var workspace = (await platform.GetWorkspaceAsync("g/p", Token))!;

        Assert.Single(await workspace.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token));
        Assert.All(_server.Requests, request => Assert.Null(request.Authorization));
    }

    [Fact]
    public void InvalidAddress_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new GitLabPlatform(new() { BaseAddress = new Uri("ftp://git.example") }));
        Assert.Throws<ArgumentException>(() => new GitLabPlatform(new() { BaseAddress = new Uri("git.example", UriKind.Relative) }));
    }

    [Fact]
    public async Task MissingScope_IsReported()
    {
        _server.On(
            "GET /api/v4/projects/g%2Fp",
            """{"error":"insufficient_scope","error_description":"The request requires higher privileges."}""",
            HttpStatusCode.Forbidden);

        var exception = await Assert.ThrowsAsync<PlatformException>(() => CreatePlatform().GetWorkspaceAsync("g/p", Token));

        Assert.Contains("The request requires higher privileges.", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("p")]
    [InlineData("g//p")]
    [InlineData("g/s/..")]
    public async Task InvalidPath_IsRejected(string path) =>
        await Assert.ThrowsAsync<ArgumentException>(() => CreatePlatform().GetWorkspaceAsync(path, Token));
}
