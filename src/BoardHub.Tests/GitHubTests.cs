using BoardHub.Core;
using BoardHub.GitHub;
using System.Net;

namespace BoardHub.Tests;

public class GitHubTests
{
    private const string Repository = """{"full_name":"o/r","name":"r","description":null,"html_url":"https://github.com/o/r"}""";

    private const string Hash = "0123456789abcdef0123456789abcdef01234567";

    private const WorkItemRelationships Hierarchy = WorkItemRelationships.Parent | WorkItemRelationships.Child;

    private readonly StubServer _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Issue(int number, string extra = "", string repository = "o/r") => $$"""
        {"number":{{number}},"repository_url":"https://api.github.com/repos/{{repository}}","html_url":"https://github.com/{{repository}}/issues/{{number}}",
         "title":"t{{number}}","state":"open","user":null,"labels":[{"name":"l"}],"assignees":[{"login":"a"}],
         "created_at":"2026-01-02T03:04:05Z","updated_at":"2026-01-02T03:04:05Z"{{extra}}}
        """;

    private static string Pull(int number, string extra = "") => $$"""
        {"number":{{number}},"html_url":"https://github.com/o/r/pull/{{number}}","title":"p","state":"closed","draft":false,
         "head":{"ref":"topic"},"base":{"ref":"main"},"created_at":"2026-01-02T03:04:05Z"{{extra}}}
        """;

    private static string Mention(string issue) =>
        "{\"event\":\"cross-referenced\",\"source\":{\"type\":\"issue\",\"issue\":" + issue + "}}";

    private GitHubPlatform CreatePlatform() =>
        new(new() { Authentication = new GitHubPatAuthentication("secret") }, _server.CreateClient);

    private async Task<IWorkspace> GetWorkspaceAsync()
    {
        _server.On("GET /repos/o/r", Repository);
        return (await CreatePlatform().GetWorkspaceAsync("o/r", Token))!;
    }

    [Fact]
    public async Task WorkItems_FollowPagesAndSkipPullRequests()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On(
                "GET /repos/o/r/issues?state=open&per_page=100",
                $"[{Issue(3, ",\"type\":{\"name\":\"Epic\"}")},{Issue(2, ",\"pull_request\":{}")}]",
                link: "<https://api.github.com/x?page=1>; rel=\"prev\", <https://api.github.com/repositories/1/issues?page=2>; rel=\"next\"")
            .On("GET /repositories/1/issues?page=2", $"[{Issue(1)}]");

        var items = await workspace.GetWorkItemsAsync(WorkItemState.Open, Token).ToListAsync(Token);

        Assert.Equal(["3", "1"], items.Select(item => item.Id));
        Assert.Equal([WorkItemKind.Epic, WorkItemKind.Issue], items.Select(item => item.Kind));
        Assert.Equal("ghost", items[0].Author);
        Assert.Equal(DateTimeKind.Utc, items[0].CreatedAt.Kind);
        Assert.All(_server.Requests, request => Assert.Equal("Bearer secret", request.Authorization));
    }

    [Fact]
    public async Task Search_QuotesWordsAndFollowsPages()
    {
        const string query = "GET /search/issues?q=%22a%22%20%22repo%3Ao%2Fx%22%20%22OR%22%20repo%3Ao%2Fr%20is%3Aissue%20state%3Aopen&per_page=100";
        var workspace = await GetWorkspaceAsync();
        _server
            .On(
                query,
                $$"""{"total_count":2,"incomplete_results":false,"items":[{{Issue(1)}}]}""",
                link: "<https://api.github.com/search/issues?page=2>; rel=\"next\"")
            .On("GET /search/issues?page=2", $$"""{"items":[{{Issue(7)}}]}""");

        var found = await workspace.SearchWorkItemsAsync("\"a repo:o/x\" OR", WorkItemState.Open, Token).ToListAsync(Token);

        Assert.Equal(["1", "7"], found.Select(item => item.Id));
        Assert.Throws<ArgumentException>(() => workspace.SearchWorkItemsAsync("\"", cancellationToken: Token));
    }

    [Fact]
    public async Task IncompleteSearchResults_AreNotCached()
    {
        const string query = "GET /search/issues?q=%22a%22%20repo%3Ao%2Fr%20is%3Aissue&per_page=100";
        _server
            .On("GET /repos/o/r", Repository)
            .On(query, """{"incomplete_results":true,"items":[]}""")
            .On(query, $$"""{"incomplete_results":false,"items":[{{Issue(1)}}]}""");
        var platform = new GitHubPlatform(new() { Cache = new PlatformRequestCache() }, _server.CreateClient);
        var workspace = (await platform.GetWorkspaceAsync("o/r", Token))!;

        Assert.Empty(await workspace.SearchWorkItemsAsync("a", cancellationToken: Token).ToListAsync(Token));
        Assert.Single(await workspace.SearchWorkItemsAsync("a", cancellationToken: Token).ToListAsync(Token));
        Assert.Single(await workspace.SearchWorkItemsAsync("a", cancellationToken: Token).ToListAsync(Token));
        Assert.Equal(3, _server.Requests.Count);
    }

    [Fact]
    public async Task WorkItemFields_AreRead()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /repos/o/r/issues/1", Issue(1, ",\"state_reason\":\"not_planned\",\"milestone\":{\"title\":\"v1\"}"))
            .On("GET /repos/o/r/issues/2", Issue(2, ",\"state_reason\":null,\"milestone\":null"));

        var item = (await workspace.GetWorkItemAsync("1", Token))!;
        var other = (await workspace.GetWorkItemAsync("2", Token))!;

        Assert.Equal("not_planned", item.StateReason);
        Assert.Equal("v1", item.Iteration);
        Assert.Null(other.StateReason);
        Assert.Null(other.Iteration);
    }

    [Fact]
    public async Task WorkItemsByCommit_AreTheIssuesTheMessageCloses()
    {
        const string message = "Fix login (#8)\\n\\nFixes #1, CLOSES: o/other#7, resolved #2\\nfixes #1, prefix #3, see #4, closes #5x, fixes ../x#6, fix o/..#6, close #9";
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"GET /repos/o/r/commits/{Hash}", "{\"commit\":{\"message\":\"" + message + "\"}}")
            .On("GET /repos/o/r/issues/1", Issue(1))
            .On("GET /repos/o/other/issues/7", Issue(7, repository: "o/other"))
            .On("GET /repos/o/r/issues/2", Issue(2, ",\"pull_request\":{}"))
            .On("GET /repos/o/r/issues/9", """{"message":"Not Found"}""", HttpStatusCode.NotFound);

        var items = await workspace.GetWorkItemsByCommitAsync(Hash, Token).ToListAsync(Token);

        Assert.Equal(["o/r 1", "o/other 7"], items.Select(item => $"{item.WorkspacePath} {item.Id}"));
    }

    [Fact]
    public async Task WorkItemsByCommit_AreEmptyForUnknownCommit()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On($"GET /repos/o/r/commits/{Hash}", """{"message":"No commit found for SHA"}""", (HttpStatusCode)422);

        Assert.Empty(await workspace.GetWorkItemsByCommitAsync(Hash, Token).ToListAsync(Token));
        Assert.Throws<ArgumentException>(() => workspace.GetWorkItemsByCommitAsync("abc", Token));
    }

    [Fact]
    public async Task PullRequestsBySourceBranch_IgnoreOtherBranches()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(
            "GET /repos/o/r/pulls?state=all&head=o%3Atopic&per_page=100",
            $"[{Pull(3)},{Pull(2, ",\"head\":{\"ref\":\"other\"}")}]");

        var pulls = await workspace.GetPullRequestsBySourceBranchAsync("topic", cancellationToken: Token).ToListAsync(Token);

        Assert.Equal("3", Assert.Single(pulls).Id);
        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsBySourceBranchAsync(string.Empty, cancellationToken: Token));
    }

    [Fact]
    public async Task MergeCommit_IsOnlyKnownOnceMerged()
    {
        const string sha = ",\"merge_commit_sha\":\"abc\"";
        var workspace = await GetWorkspaceAsync();
        _server.On(
            "GET /repos/o/r/pulls?state=all&per_page=100",
            $"[{Pull(3, sha + ",\"state\":\"open\"")},{Pull(2, sha + ",\"merged_at\":\"2026-01-03T00:00:00Z\"")},{Pull(1, sha)}]");

        var pulls = await workspace.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token);

        Assert.Equal([null, "abc", null], pulls.Select(pull => pull.MergeCommitHash));
    }

    [Fact]
    public async Task Hierarchy_CrossesRepositories()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /repos/o/r/issues/1", Issue(1))
            .On("GET /repos/o/r/issues/1/parent", """{"message":"Not Found"}""", HttpStatusCode.NotFound)
            .On("GET /repos/o/r/issues/1/sub_issues?per_page=100", $"[{Issue(7, repository: "o/other")}]")
            .On("GET /repos/o/other/issues/7/parent", Issue(1));

        var root = (await workspace.GetWorkItemAsync("1", Token))!;
        var hierarchy = await root.GetLinkedWorkItemsAsync(Hierarchy, Token).ToListAsync(Token);

        var child = Assert.Single(hierarchy);
        Assert.Equal(WorkItemRelationships.Child, child.Relationships);
        Assert.Equal("o/other", child.WorkItem.WorkspacePath);
        Assert.Equal(["o/r 1: Parent"], await child.WorkItem.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token).DescribeAsync());
    }

    [Fact]
    public async Task LinkedWorkItems_AreRequestedWhileEnumerating()
    {
        const string children = "GET /repos/o/r/issues/1/sub_issues?";
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /repos/o/r/issues/1", Issue(1))
            .On($"{children}per_page=100", $"[{Issue(2)}]", link: "<https://api.github.com/repos/o/r/issues/1/sub_issues?page=2>; rel=\"next\"")
            .On($"{children}page=2", $"[{Issue(3)}]");

        var item = (await workspace.GetWorkItemAsync("1", Token))!;
        var links = item.GetLinkedWorkItemsAsync(WorkItemRelationships.Child, Token);
        Assert.Equal(2, _server.Requests.Count);

        Assert.Equal(["o/r 2: Child", "o/r 3: Child"], await links.DescribeAsync());
        Assert.Empty(await item.GetLinkedWorkItemsAsync(WorkItemRelationships.None, Token).DescribeAsync());
        Assert.Empty(await item.GetPullRequestsAsync(PullRequestRelationships.None, Token).DescribeAsync());
        Assert.Equal(4, _server.Requests.Count);
    }

    [Fact]
    public async Task LinkedWorkItems_CombineEverySource()
    {
        const string path = "/repos/o/r/issues/1";
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"GET {path}", Issue(1, ",\"body\":\"see #1, #3, O/R#3, `#90` and https://github.com/o/other/issues/7#issuecomment-1\""))
            .On($"GET {path}/parent", Issue(2))
            .On($"GET {path}/sub_issues?per_page=100", $"[{Issue(3)}]")
            .On($"GET {path}/dependencies/blocked_by?per_page=100", $"[{Issue(3)}]")
            .On($"GET {path}/dependencies/blocking?per_page=100", $"[{Issue(7, repository: "o/other")}]")
            .On($"GET {path}/timeline?per_page=100", $$"""
                [{"event":"labeled"},{"event":"commented","body":"like #4 and #5, not #6"},{"event":"reviewed","body":null},
                 {{Mention(Issue(2))}},{{Mention(Issue(8, ",\"pull_request\":{}"))}}]
                """)
            .On("POST /graphql", """
                {"data":{"repository":{"issue":{
                  "trackedInIssues":{"nodes":[{"number":2,"repository":{"nameWithOwner":"o/r"}}]},"trackedIssues":{"nodes":[null]},
                  "duplicateOf":{"number":9,"repository":{"nameWithOwner":"o/r"}},
                  "timelineItems":{"nodes":[
                    {"duplicate":{"number":4,"repository":{"nameWithOwner":"o/r"},"duplicateOf":{"number":1,"repository":{"nameWithOwner":"o/r"}}}},
                    {"duplicate":{"number":10,"repository":{"nameWithOwner":"o/r"},"duplicateOf":null}},
                    {"duplicate":{}},{"duplicate":null},{}]}}}}}
                """)
            .On("GET /repos/o/r/issues/9", Issue(9))
            .On("GET /repos/o/r/issues/4", Issue(4))
            .On("GET /repos/o/r/issues/5", """{"message":"Not Found"}""", HttpStatusCode.NotFound)
            .On("GET /repos/o/r/issues/6", Issue(6, ",\"pull_request\":{}"));

        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.Equal(
            [
                "o/r 2: Parent, Mentioning, Tracking",
                "o/r 3: Child, Blocker, Mentioned",
                "o/r 9: Original",
                "o/r 4: Duplicate, Mentioned",
                "o/other 7: Blocked, Mentioned",
            ],
            await item.GetLinkedWorkItemsAsync(cancellationToken: Token).DescribeAsync());
        var query = _server.Requests.Single(request => request.Request == "POST /graphql").Body!;
        Assert.DoesNotContain("subIssues", query);
        Assert.Contains("itemTypes: [MARKED_AS_DUPLICATE_EVENT]", query);
    }

    [Fact]
    public async Task WithoutAuthentication_LinksThatNeedItAreSkipped()
    {
        const string timeline = "?per_page=100";
        const string path = "/repos/o/r/issues";
        _server
            .On("GET /repos/o/r", Repository)
            .On($"GET {path}/1", Issue(1))
            .On($"GET {path}/1/parent", Issue(2))
            .On($"GET {path}/1/sub_issues?per_page=100", "[]")
            .On($"GET {path}/1/dependencies/blocked_by?per_page=100", "[]")
            .On($"GET {path}/1/dependencies/blocking?per_page=100", "[]")
            .On($"GET {path}/1/timeline{timeline}", "[]")
            .On($"GET {path}/1/timeline{timeline}", "[]")
            .On("GET /repos/o/r/pulls/3", Pull(3, ",\"body\":\"Fixes #1\""))
            .On($"GET {path}/3/timeline{timeline}", "[]")
            .On($"GET {path}/1", Issue(1));
        var workspace = (await new GitHubPlatform(null, _server.CreateClient).GetWorkspaceAsync("o/r", Token))!;
        var item = (await workspace.GetWorkItemAsync("1", Token))!;
        var pull = (await workspace.GetPullRequestAsync("3", Token))!;

        Assert.Equal(["o/r 2: Parent"], await item.GetLinkedWorkItemsAsync(cancellationToken: Token).DescribeAsync());
        Assert.Empty(await item.GetPullRequestsAsync(cancellationToken: Token).DescribeAsync());
        Assert.Equal(["o/r 1: Mentions"], await pull.GetWorkItemsAsync(cancellationToken: Token).DescribeAsync());
        Assert.Empty(await pull.GetWorkItemsAsync(PullRequestRelationships.Closes, Token).DescribeAsync());
    }

    [Theory]
    [InlineData("#1, GH-2 (#3) o/x.y#4: fixes #5.", "o/r 1|o/r 2|o/r 3|o/x.y 4|o/r 5")]
    [InlineData("https://github.com/o/x/pull/1#discussion_r1 [text](https://github.com/o/x/issues/2)", "o/x 1|o/x 2")]
    [InlineData("https://gitlab.com/o/x/issues/1 [text](#2) &#39; a#3 x/o/r#4 #5a ##6 ``#7``", "")]
    public void References_FollowTheSyntaxOfGitHub(string text, string expected)
    {
        var references = GitHubLinks.FindReferences(text, "o/r", new Uri("https://github.com/o/r/issues/9"));

        Assert.Equal(expected, string.Join("|", references.Select(reference => $"{reference.WorkspacePath} {reference.Id}")));
    }

    [Fact]
    public async Task WorkItemPullRequests_AreTheReadableOnes()
    {
        static string Base(string repository) => $$"""
            ,"base":{"ref":"main","repo":{"full_name":"{{repository}}","name":"r","html_url":"https://github.com/{{repository}}"} }
            """;
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /repos/o/r/issues/1", Issue(1, ",\"body\":\"caused by #6\""))
            .On("POST /graphql", """
                {"data":{"repository":{"issue":{"closedByPullRequestsReferences":{"nodes":[
                   {"number":5,"repository":{"nameWithOwner":"o/r"}},null,{"number":2,"repository":{"nameWithOwner":"o/other"}}]}}}},
                 "errors":[{"message":"Resource protected by organization SAML enforcement."}]}
                """)
            .On("GET /repos/o/r/issues/1/timeline?per_page=100", $$"""
                [{{Mention(Issue(5, ",\"pull_request\":{}"))}},{{Mention(Issue(3))}}]
                """)
            .On("GET /repos/o/r/pulls/5", Pull(5, Base("o/r")))
            .On("GET /repos/o/r/pulls/6", """{"message":"Not Found"}""", HttpStatusCode.NotFound)
            .On("GET /repos/o/other/pulls/2", Pull(2, Base("o/other") + ",\"created_at\":\"2026-02-01T00:00:00Z\""));

        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.Equal(
            ["o/other 2: Closes", "o/r 5: Closes, Mentions"],
            await item.GetPullRequestsAsync(cancellationToken: Token).DescribeAsync());
        var body = _server.Requests.Single(request => request.Request == "POST /graphql").Body!;
        Assert.Contains("issue(number: $number) { closedByPullRequestsReferences(first: 100, includeClosedPrs: true) {", body);
    }

    [Fact]
    public async Task PullRequests_DistinguishMergedFromClosed()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(
            "GET /repos/o/r/pulls?state=closed&per_page=100",
            $"[{Pull(2, ",\"merged_at\":\"2026-01-03T00:00:00Z\"")},{Pull(1)}]");

        var merged = await workspace.GetPullRequestsAsync(PullRequestState.Merged, Token).ToListAsync(Token);

        Assert.Equal("2", Assert.Single(merged).Id);
    }

    [Fact]
    public async Task PullRequestDiscussions_CombineCommentsReviewsAndThreads()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /repos/o/r/pulls/1", Pull(1))
            .On("GET /repos/o/r/issues/1/comments?per_page=100", """[{"body":"plain","created_at":"2026-01-03T00:00:00Z"}]""")
            .On("GET /repos/o/r/pulls/1/reviews?per_page=100", """
                [{"body":"summary","submitted_at":"2026-01-02T00:00:00Z"},{"body":"","submitted_at":"2026-01-02T00:00:00Z"},{"body":"pending"}]
                """)
            .On("GET /repos/o/r/pulls/1/comments?per_page=100", """
                [{"id":10,"body":"question","path":"a.cs","line":null,"original_line":5,"created_at":"2026-01-01T00:00:00Z"},
                 {"id":11,"in_reply_to_id":10,"body":"answer","path":"a.cs","created_at":"2026-01-04T00:00:00Z"}]
                """);

        var pull = (await workspace.GetPullRequestAsync("1", Token))!;
        var discussions = await pull.GetDiscussionsAsync(Token).ToListAsync(Token);

        Assert.Equal(
            ["question|answer", "summary", "plain"],
            discussions.Select(discussion => string.Join("|", discussion.Comments.Select(comment => comment.Content))));
        Assert.Equal("a.cs", discussions[0].FilePath);
        Assert.Equal(5, discussions[0].Line);
    }

    [Fact]
    public async Task PullRequestsByCommit_CanLiveInTheUpstreamRepository()
    {
        const string upstream = """
            ,"base":{"ref":"main","repo":{"full_name":"up/r","name":"r","html_url":"https://github.com/up/r"}},"created_at":"2026-02-01T00:00:00Z"
            """;
        var workspace = await GetWorkspaceAsync();
        _server.On($"GET /repos/o/r/commits/{Hash}/pulls?per_page=100", $"[{Pull(1)},{Pull(2, upstream)}]");

        var pulls = await workspace.GetPullRequestsByCommitAsync(Hash.ToUpperInvariant(), Token).ToListAsync(Token);

        Assert.Equal(["up/r 2", "o/r 1"], pulls.Select(pull => $"{pull.WorkspacePath} {pull.Id}"));
    }

    [Fact]
    public async Task PullRequestsByCommit_AcceptAbbreviatedAndSha256Hashes()
    {
        var workspace = await GetWorkspaceAsync();
        foreach (var hash in new[] { "0123abc", new string('a', 64) })
        {
            _server.On($"GET /repos/o/r/commits/{hash}/pulls?per_page=100", $"[{Pull(1)}]");
            Assert.Single(await workspace.GetPullRequestsByCommitAsync(hash, Token).ToListAsync(Token));
        }
    }

    [Fact]
    public async Task PullRequestsByCommit_AreEmptyForUnknownCommit()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(
            $"GET /repos/o/r/commits/{Hash}/pulls?per_page=100", """{"message":"No commit found for SHA"}""", (HttpStatusCode)422);

        Assert.Empty(await workspace.GetPullRequestsByCommitAsync(Hash, Token).ToListAsync(Token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("z123456789abcdef0123456789abcdef01234567")]
    public async Task InvalidCommitHash_IsRejected(string hash)
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsByCommitAsync(hash, Token));
    }

    [Fact]
    public async Task PullRequestWorkItems_AreTheReadableLinkedIssues()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /repos/o/r/pulls/1", Pull(1))
            .On("POST /graphql", """
                {"data":{"repository":{"pullRequest":{"closingIssuesReferences":{"nodes":[
                   {"number":5,"repository":{"nameWithOwner":"o/r"}},null,{"number":7,"repository":{"nameWithOwner":"o/other"}}]}}}},
                 "errors":[{"message":"Resource protected by organization SAML enforcement."}]}
                """)
            .On("GET /repos/o/r/issues/1/timeline?per_page=100", $$"""
                [{"event":"commented","body":"also #6"},{{Mention(Issue(5))}}]
                """)
            .On("GET /repos/o/r/issues/6", Issue(6))
            .On("GET /repos/o/other/issues/7", Issue(7, repository: "o/other"));

        var pull = (await workspace.GetPullRequestAsync("1", Token))!;

        Assert.Equal(
            ["o/r 5: Closes, MentionedBy", "o/other 7: Closes", "o/r 6: Mentions"],
            await pull.GetWorkItemsAsync(cancellationToken: Token).DescribeAsync());
        var body = _server.Requests.Single(request => request.Request == "POST /graphql").Body!;
        Assert.Contains(
            """
            "variables":{"owner":"o","name":"r","number":1}
            """,
            body);
    }

    [Fact]
    public async Task PullRequestWorkItems_ReportGraphQLErrors()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /repos/o/r/pulls/1", Pull(1))
            .On("POST /graphql", """{"data":{"repository":null},"errors":[{"message":"Could not resolve"}]}""");

        var pull = (await workspace.GetPullRequestAsync("1", Token))!;
        var exception = await Assert.ThrowsAsync<PlatformException>(async () => await pull.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token));

        Assert.Contains("Could not resolve", exception.Message);
    }

    [Fact]
    public async Task WithoutAuthentication_RequestsAreAnonymous()
    {
        _server.On("GET /repos/o/r", Repository);

        Assert.NotNull(await new GitHubPlatform(null, _server.CreateClient).GetWorkspaceAsync("o/r", Token));
        Assert.Null(Assert.Single(_server.Requests).Authorization);
    }

    [Theory]
    [InlineData("https://github.example")]
    [InlineData("https://github.example/api/v3/")]
    public async Task Server_ReadsTheHierarchyWithGraphQL(string address)
    {
        const string api = "/api/v3/repos";
        static string ServerIssue(int number, string repository = "o/r") =>
            Issue(number, repository: repository).Replace("https://api.github.com/", "https://github.example/api/v3/");
        _server
            .On($"GET {api}/o/r", """{"full_name":"o/r","name":"r","html_url":"https://github.example/o/r"}""")
            .On($"GET {api}/o/r/issues/1", ServerIssue(1))
            .On("POST /api/graphql", """
                {"data":{"repository":{"issue":{"parent":null,"subIssues":{"nodes":[{"number":7,"repository":{"nameWithOwner":"o/other"}},null]}}}}}
                """)
            .On($"GET {api}/o/other/issues/7", ServerIssue(7, "o/other"))
            .On("POST /api/graphql", """
                {"data":{"repository":{"issue":{"parent":{"number":1,"repository":{"nameWithOwner":"o/r"}}}}}}
                """)
            .On($"GET {api}/o/r/issues/1", ServerIssue(1));
        var platform = new GitHubPlatform(
            new() { BaseAddress = new Uri(address), Authentication = new GitHubPatAuthentication("secret") }, _server.CreateClient);

        var workspace = (await platform.GetWorkspaceAsync("o/r", Token))!;
        var root = (await workspace.GetWorkItemAsync("1", Token))!;
        var link = Assert.Single(await root.GetLinkedWorkItemsAsync(Hierarchy, Token).ToListAsync(Token));
        var child = link.WorkItem;

        Assert.Equal(WorkItemRelationships.Child, link.Relationships);
        Assert.Equal("o/r", root.WorkspacePath);
        Assert.Equal("o/other", child.WorkspacePath);
        Assert.Equal(["o/r 1: Parent"], await child.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token).DescribeAsync());
        Assert.All(_server.Hosts, host => Assert.Equal("github.example", host));
        var queries = _server.Requests.Where(request => request.Request == "POST /api/graphql").Select(request => request.Body!).ToList();
        Assert.Contains(
            "issue(number: $number) { parent { number repository { nameWithOwner } } subIssues(first: 100) { nodes { number repository { nameWithOwner } } } }",
            queries[0]);
        Assert.Contains("issue(number: $number) { parent { number repository { nameWithOwner } } } }", queries[1]);
    }

    [Fact]
    public async Task Server_ReportsAnUnreadableHierarchy()
    {
        var issue = Issue(1).Replace("https://api.github.com/", "https://github.example/api/v3/");
        _server
            .On("GET /api/v3/repos/o/r", Repository)
            .On("GET /api/v3/repos/o/r/issues/1", issue)
            .On("POST /api/graphql", """{"data":{"repository":{"issue":null}},"errors":[{"message":"Could not resolve"}]}""");
        var platform = new GitHubPlatform(
            new() { BaseAddress = new Uri("https://github.example"), Authentication = new GitHubPatAuthentication("secret") },
            _server.CreateClient);

        var workspace = (await platform.GetWorkspaceAsync("o/r", Token))!;
        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        await Assert.ThrowsAsync<PlatformException>(
            async () => await item.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token).ToListAsync(Token));
    }

    [Fact]
    public async Task AddressOfGitHubItself_UsesItsSeparateApiHost()
    {
        _server.On("GET /repos/o/r", Repository);
        var platform = new GitHubPlatform(new() { BaseAddress = new Uri("https://github.com") }, _server.CreateClient);

        Assert.NotNull(await platform.GetWorkspaceAsync("o/r", Token));
        Assert.Equal("api.github.com", Assert.Single(_server.Hosts));
    }

    [Fact]
    public void InvalidAddress_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new GitHubPlatform(new() { BaseAddress = new Uri("ftp://github.example") }));
        Assert.Throws<ArgumentException>(() => new GitHubPlatform(new() { BaseAddress = new Uri("github.example", UriKind.Relative) }));
    }

    [Fact]
    public async Task RenamedRepository_IsFollowedWithCredentials()
    {
        _server
            .On("GET /repos/old/r", "{}", HttpStatusCode.MovedPermanently, location: "https://api.github.com/repositories/1")
            .On("GET /repositories/1", Repository);

        Assert.Equal("o/r", (await CreatePlatform().GetWorkspaceAsync("old/r", Token))!.Path);
        Assert.All(_server.Requests, request => Assert.Equal("Bearer secret", request.Authorization));
    }

    [Fact]
    public async Task NextPageOnAnotherHost_DoesNotGetCredentials()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On("GET /repos/o/r/issues?state=all&per_page=100", "[]", link: "<https://evil.example/>; rel=\"next\"");

        await Assert.ThrowsAsync<PlatformException>(
            async () => await workspace.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token));
        Assert.Equal(2, _server.Requests.Count);
    }

    [Fact]
    public async Task Failure_ReportsStatusAndMessage()
    {
        _server.On("GET /repos/o/r", """{"message":"Bad credentials"}""", HttpStatusCode.Unauthorized);

        var exception = await Assert.ThrowsAsync<PlatformException>(() => CreatePlatform().GetWorkspaceAsync("o/r", Token));

        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
        Assert.Contains("Bad credentials", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("o")]
    [InlineData("o/r/x")]
    [InlineData("o/..")]
    public async Task InvalidPath_IsRejected(string path) =>
        await Assert.ThrowsAsync<ArgumentException>(() => CreatePlatform().GetWorkspaceAsync(path, Token));
}
