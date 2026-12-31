using BoardHub.Core;
using BoardHub.Forgejo;
using BoardHub.Gitea;
using BoardHub.Gitea.Internal;
using System.Net;

namespace BoardHub.Tests;

public class GiteaTests
{
    private const string Repository = """
        {"full_name":"o/r","name":"r","description":"","html_url":"https://gitea.com/o/r","empty":false,"has_issues":true,"has_pull_requests":true}
        """;

    private const string Hash = "0123456789abcdef0123456789abcdef01234567";
    private const string CommitOptions = "stat=false&verification=false&files=false";
    private const string NotFound = """{"message":"not found"}""";

    private const string IsPull = ",\"pull_request\":{\"merged\":false}";

    private readonly StubServer _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Issue(int number, string extra = "", string repository = "o/r") => $$"""
        {"number":{{number}},"repository":{"full_name":"{{repository}}"},"html_url":"https://gitea.com/{{repository}}/issues/{{number}}",
         "title":"t{{number}}","body":"","state":"open","user":{"login":"u"},"labels":[{"name":"l"}],"assignees":[{"login":"a"}],"milestone":null,
         "created_at":"2026-01-02T03:04:05Z","updated_at":"2026-01-02T03:04:05Z","closed_at":null,"pull_request":null{{extra}}}
        """;

    private static string Pull(int number, string extra = "", string repository = "o/r", string branch = "topic", string sha = "head") => $$"""
        {"number":{{number}},"html_url":"https://gitea.com/{{repository}}/pulls/{{number}}","title":"p","body":"","state":"open","draft":false,"merged":false,
         "labels":[],"head":{"label":"{{branch}}","ref":"{{branch}}","sha":"{{sha}}","repo":null},"merge_base":"base{{number}}",
         "base":{"label":"main","ref":"main","sha":"b","repo":{"full_name":"{{repository}}","name":"r","html_url":"https://gitea.com/{{repository}}"} },
         "created_at":"2026-01-02T03:04:05Z","closed_at":null,"merged_at":null,"merge_commit_sha":null{{extra}}}
        """;

    private static string Commit(string sha, string message = "m", string created = "2026-01-02T00:00:00Z") =>
        "{\"sha\":\"" + sha + "\",\"created\":\"" + created + "\",\"commit\":{\"message\":\"" + message + "\"}}";

    private static string Reference(string action, string source) =>
        "{\"type\":\"pull_ref\",\"ref_action\":\"" + action + "\",\"ref_issue\":" + source + "}";

    private static string Comment(string body) => "{\"type\":\"comment\",\"body\":\"" + body + "\",\"ref_issue\":null}";

    private static string Describe(IWorkspaceItem item) => $"{item.WorkspacePath} {item.Id}";

    private GiteaPlatform CreatePlatform() =>
        new(new() { Authentication = new GiteaPatAuthentication("secret") }, _server.CreateClient);

    private async Task<IWorkspace> GetWorkspaceAsync(string repository = Repository)
    {
        _server.On("GET /api/v1/repos/o/r", repository);
        return (await CreatePlatform().GetWorkspaceAsync("o/r", Token))!;
    }

    private async Task<IWorkItem> GetWorkItemAsync(string issue)
    {
        var workspace = await GetWorkspaceAsync();
        _server.On("GET /api/v1/repos/o/r/issues/1", issue);
        return (await workspace.GetWorkItemAsync("1", Token))!;
    }

    private async Task<IPullRequest> GetPullRequestAsync(string pull)
    {
        var workspace = await GetWorkspaceAsync();
        _server.On("GET /api/v1/repos/o/r/pulls/1", pull);
        return (await workspace.GetPullRequestAsync("1", Token))!;
    }

    [Fact]
    public async Task Platforms_HaveTheirOwnDefaultAddress()
    {
        _server.On("GET /api/v1/repos/o/r", Repository).On("GET /api/v1/repos/o/r", Repository);
        var gitea = new GiteaPlatform(null, _server.CreateClient);
        var forgejo = new ForgejoPlatform(null, _server.CreateClient);

        Assert.NotNull(await gitea.GetWorkspaceAsync("o/r", Token));
        Assert.NotNull(await forgejo.GetWorkspaceAsync("o/r", Token));

        Assert.Equal(["Gitea", "Forgejo"], [gitea.Name, forgejo.Name]);
        Assert.Equal(["gitea.com", "codeberg.org"], _server.Hosts);
        Assert.All(_server.Requests, request => Assert.Null(request.Authorization));
    }

    [Fact]
    public async Task Forgejo_UsesAllItsOptions()
    {
        _server.On("GET /code/api/v1/repos/o/r", Repository);
        var platform = new ForgejoPlatform(
            new()
            {
                BaseAddress = new Uri("https://git.example/code"),
                Authentication = new ForgejoPatAuthentication("secret"),
                Cache = new PlatformRequestCache(),
            },
            _server.CreateClient);

        Assert.NotNull(await platform.GetWorkspaceAsync("o/r", Token));
        Assert.NotNull(await platform.GetWorkspaceAsync("o/r", Token));

        Assert.Equal("git.example", Assert.Single(_server.Hosts));
        Assert.Equal("Bearer secret", Assert.Single(_server.Requests).Authorization);
        Assert.Throws<ArgumentException>(() => new ForgejoPatAuthentication(" "));
    }

    [Theory]
    [InlineData("https://git.example/code")]
    [InlineData("https://git.example/code/")]
    public async Task Instance_CanLiveBelowAPath(string address)
    {
        _server.On("GET /code/api/v1/repos/o/r", Repository);
        var platform = new GiteaPlatform(new() { BaseAddress = new Uri(address) }, _server.CreateClient);

        Assert.NotNull(await platform.GetWorkspaceAsync("o/r", Token));
        Assert.Equal("git.example", Assert.Single(_server.Hosts));
    }

    [Fact]
    public void InvalidAddress_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new GiteaPlatform(new() { BaseAddress = new Uri("ftp://git.example") }));
        Assert.Throws<ArgumentException>(() => new ForgejoPlatform(new() { BaseAddress = new Uri("git.example", UriKind.Relative) }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("o")]
    [InlineData("o/r/x")]
    [InlineData("o/..")]
    public async Task InvalidPath_IsRejected(string path) =>
        await Assert.ThrowsAsync<ArgumentException>(() => CreatePlatform().GetWorkspaceAsync(path, Token));

    [Fact]
    public async Task RenamedRepository_IsFollowedWithCredentials()
    {
        _server
            .On("GET /api/v1/repos/old/r", string.Empty, HttpStatusCode.MovedPermanently, location: "https://gitea.com/api/v1/repos/o/r")
            .On("GET /api/v1/repos/o/r", Repository);

        Assert.Equal("o/r", (await CreatePlatform().GetWorkspaceAsync("old/r", Token))!.Path);
        Assert.All(_server.Requests, request => Assert.Equal("Bearer secret", request.Authorization));
    }

    [Fact]
    public async Task WorkItems_FollowPages()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On(
                "GET /api/v1/repos/o/r/issues?type=issues&state=open&limit=50",
                $"[{Issue(3)}]",
                link: "<https://gitea.com/api/v1/repos/o/r/issues?page=2>; rel=\"next\",<https://gitea.com/api/v1/repos/o/r/issues?page=2>; rel=\"last\"")
            .On("GET /api/v1/repos/o/r/issues?page=2", $"[{Issue(1)}]");

        var items = await workspace.GetWorkItemsAsync(WorkItemState.Open, Token).ToListAsync(Token);

        Assert.Equal(["3", "1"], items.Select(item => item.Id));
        Assert.All(_server.Requests, request => Assert.Equal("Bearer secret", request.Authorization));
    }

    [Fact]
    public async Task WorkItemFields_AreRead()
    {
        var item = await GetWorkItemAsync(Issue(1, """
            ,"state":"closed","body":"d","milestone":{"title":"v1"},"created_at":"2026-01-02T01:00:00+02:00","closed_at":"2026-01-03T00:00:00Z"
            """));

        Assert.Equal(WorkItemState.Closed, item.State);
        Assert.Equal("closed", item.StateName);
        Assert.Equal(WorkItemKind.Issue, item.Kind);
        Assert.Equal("d", item.Description);
        Assert.Equal("u", item.Author);
        Assert.Equal("v1", item.Iteration);
        Assert.Equal(["l"], item.Labels);
        Assert.Equal(["a"], item.Assignees);
        Assert.Equal(new DateTime(2026, 01, 01, 23, 00, 00, DateTimeKind.Utc), item.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, item.CreatedAt.Kind);
        Assert.Equal(new DateTime(2026, 01, 03, 00, 00, 00, DateTimeKind.Utc), item.ClosedAt);
    }

    [Fact]
    public async Task WorkItemFields_CanBeMissing()
    {
        var item = await GetWorkItemAsync(Issue(1, ",\"labels\":null,\"assignees\":null,\"user\":null"));

        Assert.Null(item.Description);
        Assert.Null(item.Iteration);
        Assert.Null(item.ClosedAt);
        Assert.Empty(item.Labels);
        Assert.Empty(item.Assignees);
        Assert.Equal("Ghost", item.Author);
        Assert.Empty(await item.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent | WorkItemRelationships.Child, Token).ToListAsync(Token));
    }

    [Fact]
    public async Task PullRequest_IsNoWorkItem()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On("GET /api/v1/repos/o/r/issues/1", Issue(1, ",\"pull_request\":{\"merged\":false}"))
            .On("GET /api/v1/repos/o/r/issues/2", NotFound, HttpStatusCode.NotFound);

        Assert.Null(await workspace.GetWorkItemAsync("1", Token));
        Assert.Null(await workspace.GetWorkItemAsync("2", Token));
    }

    [Fact]
    public async Task Search_ChecksTheWordsThatAreNotSent()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(
            "GET /api/v1/repos/o/r/issues?type=issues&state=closed&q=timeout&limit=50",
            $"[{Issue(3, ",\"title\":\"Login\",\"body\":\"has a TIMEOUT\"")},{Issue(2, ",\"title\":\"timeout\"")},{Issue(1, ",\"title\":\"login\"")}]");

        var found = await workspace.SearchWorkItemsAsync("\"login -timeout\"", WorkItemState.Closed, Token).ToListAsync(Token);

        Assert.Equal(["3"], found.Select(item => item.Id));
        Assert.Throws<ArgumentException>(() => workspace.SearchWorkItemsAsync("-", cancellationToken: Token));
    }

    [Theory]
    [InlineData("\"empty\":true", 1)]
    [InlineData("\"has_issues\":false,\"has_pull_requests\":false", 0)]
    public async Task UnavailableParts_AreEmpty(string settings, int issueRequests)
    {
        var workspace = await GetWorkspaceAsync($$"""{"full_name":"o/r","name":"r","html_url":"https://gitea.com/o/r",{{settings}}}""");
        _server.On("GET /api/v1/repos/o/r/issues?type=issues&state=all&limit=50", "[]");

        Assert.Empty(await workspace.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token));
        Assert.Empty(await workspace.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token));
        Assert.Equal(1 + issueRequests, _server.Requests.Count);
    }

    [Fact]
    public async Task LinkedWorkItems_AreTheReadableIssues()
    {
        const string hidden = """
            {"number":0,"title":"HIDDEN","html_url":"","repository":null,"state":"open","created_at":"1970-01-01T00:00:00Z","updated_at":"1970-01-01T00:00:00Z"}
            """;
        var item = await GetWorkItemAsync(Issue(1, ",\"body\":\"like #2, #1 and `#90`\""));
        _server
            .On("GET /api/v1/repos/o/r/issues/1/dependencies?page=1&limit=50", $"[{Issue(2)},{hidden}]")
            .On("GET /api/v1/repos/o/r/issues/1/dependencies?page=2&limit=50", $"[{Issue(3, IsPull)},{Issue(4)}]")
            .On("GET /api/v1/repos/o/r/issues/1/dependencies?page=3&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/issues/1/blocks?page=1&limit=50", $"[{Issue(7, repository: "o/other")}]")
            .On("GET /api/v1/repos/o/r/issues/1/blocks?page=2&limit=50", "null")
            .On(
                "GET /api/v1/repos/o/r/issues/1/timeline?page=1&limit=50",
                $"[{Reference("none", Issue(4))},{Reference("closes", Issue(5, IsPull))},{Comment("and o/other#8")},{{\"type\":\"label\",\"body\":\"#91\"}}]")
            .On("GET /api/v1/repos/o/r/issues/1/timeline?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/other/issues/8", Issue(8, repository: "o/other"));

        Assert.Equal(
            ["o/r 2: Blocker, Mentioned", "o/r 4: Blocker, Mentioning", "o/other 7: Blocked", "o/other 8: Mentioned"],
            await item.GetLinkedWorkItemsAsync(cancellationToken: Token).DescribeAsync());
    }

    [Fact]
    public async Task Dependencies_CanBeTurnedOff()
    {
        var item = await GetWorkItemAsync(Issue(1));
        _server.On("GET /api/v1/repos/o/r/issues/1/dependencies?page=1&limit=50", NotFound, HttpStatusCode.NotFound);

        Assert.Empty(await item.GetLinkedWorkItemsAsync(WorkItemRelationships.Blocker, Token).ToListAsync(Token));
    }

    [Fact]
    public async Task WorkItemPullRequests_AreTheReadableOnes()
    {
        var item = await GetWorkItemAsync(Issue(1, ",\"body\":\"broken by !6\""));
        _server
            .On(
                "GET /api/v1/repos/o/r/issues/1/timeline?page=1&limit=50",
                $"[{Reference("closes", Issue(5, IsPull))},{Reference("none", Issue(6, IsPull))},{Reference("closes", Issue(5, IsPull))}]")
            .On(
                "GET /api/v1/repos/o/r/issues/1/timeline?page=2&limit=50",
                $"[{{\"type\":\"comment\",\"ref_action\":\"none\",\"ref_issue\":null}},{Reference("reopens", Issue(2, IsPull, "o/other"))},{Reference("closes", Issue(9, IsPull))},{Reference("none", Issue(3))}]")
            .On("GET /api/v1/repos/o/r/issues/1/timeline?page=3&limit=50", "null")
            .On("GET /api/v1/repos/o/r/issues/1/dependencies?page=1&limit=50", $"[{Issue(5, IsPull)},{Issue(4)}]")
            .On("GET /api/v1/repos/o/r/issues/1/dependencies?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/issues/1/blocks?page=1&limit=50", $"[{Issue(6, IsPull)}]")
            .On("GET /api/v1/repos/o/r/issues/1/blocks?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/pulls/5", Pull(5))
            .On("GET /api/v1/repos/o/r/pulls/6", Pull(6, ",\"created_at\":\"2026-01-01T00:00:00Z\""))
            .On("GET /api/v1/repos/o/r/pulls/9", NotFound, HttpStatusCode.NotFound)
            .On("GET /api/v1/repos/o/other/pulls/2", Pull(2, ",\"created_at\":\"2026-02-01T00:00:00Z\"", "o/other"));

        Assert.Equal(
            ["o/other 2: Reopens, Mentions", "o/r 5: Closes, Mentions, Blocks", "o/r 6: Mentions, MentionedBy, BlockedBy"],
            await item.GetPullRequestsAsync(cancellationToken: Token).DescribeAsync());
    }

    [Fact]
    public async Task PullRequestWorkItems_ComeFromTheTitleDescriptionAndComments()
    {
        var pull = await GetPullRequestAsync(Pull(1, ",\"title\":\"Fix login, fixes #2\",\"body\":\"Closes #2\\n\\nresolves o/other#3, `closes #4`, see #5\""));
        _server
            .On(
                "GET /api/v1/repos/o/r/issues/1/comments",
                """[{"body":"reopens #6","created_at":"2026-01-03T00:00:00Z"},{"body":"closes #7, closes #8","created_at":"2026-01-03T00:00:00Z"}]""")
            .On("GET /api/v1/repos/o/r/issues/1/timeline?page=1&limit=50", $"[{Reference("none", Issue(6))},{Reference("none", Issue(9, IsPull))}]")
            .On("GET /api/v1/repos/o/r/issues/1/timeline?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/issues/1/blocks?page=1&limit=50", $"[{Issue(10)}]")
            .On("GET /api/v1/repos/o/r/issues/1/blocks?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/issues/1/dependencies?page=1&limit=50", $"[{Issue(11)}]")
            .On("GET /api/v1/repos/o/r/issues/1/dependencies?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/issues/2", Issue(2))
            .On("GET /api/v1/repos/o/other/issues/3", Issue(3, repository: "o/other"))
            .On("GET /api/v1/repos/o/r/issues/5", Issue(5))
            .On("GET /api/v1/repos/o/r/issues/7", Issue(7, IsPull))
            .On("GET /api/v1/repos/o/r/issues/8", NotFound, HttpStatusCode.NotFound);

        Assert.Equal(
            [
                "o/r 2: Closes, Mentions",
                "o/other 3: Closes, Mentions",
                "o/r 5: Mentions",
                "o/r 6: Reopens, Mentions, MentionedBy",
                "o/r 10: Blocks",
                "o/r 11: BlockedBy",
            ],
            await pull.GetWorkItemsAsync(cancellationToken: Token).DescribeAsync());
    }

    [Theory]
    [InlineData("Closes #1", "o/r 1")]
    [InlineData("closes: #1, RESOLVED x/y.z#2; (fix #3) [fixed #4]", "o/r 1|x/y.z 2|o/r 3|o/r 4")]
    [InlineData("closes #1, #2 and #3", "o/r 1")]
    [InlineData("fix !1", "o/r 1")]
    [InlineData("Fixes https://git.example/code/x/y/issues/1.", "x/y 1")]
    [InlineData("Fixes https://git.example/x/y/issues/1, fixes https://gitea.com/x/y/issues/2", "")]
    [InlineData("Fix (#8), prefix #3, closes  #4, closes\n#4, closing #4, closes #5x, \"closes #6\", closes issue #7, fixes ../x#8, fixes x/..#9", "")]
    public void ClosingReferences_FollowTheDefaultKeywords(string message, string expected)
    {
        var repository = new RepositoryDto { FullName = "o/r", HtmlUrl = "https://git.example/code/o/r" };

        var references = GiteaLinks.FindClosingReferences(message, repository);

        Assert.Equal(expected, string.Join("|", references.Select(reference => $"{reference.WorkspacePath} {reference.Number}")));
    }

    [Theory]
    [InlineData("`closes #1` closes #2 `closes #3`", "2")]
    [InlineData("```sh\ngit commit -m \"x\ncloses #1\n```\ncloses #2", "2")]
    [InlineData("a ` closes #1", "1")]
    [InlineData(null, "")]
    public void ClosingReferences_IgnoreCodeInMarkdown(string? text, string expected)
    {
        var references = GiteaLinks.FindReferencesInMarkdown(text, "o/r", "https://gitea.com/o/r/issues/1")
            .Where(reference => reference.Relationships.HasFlag(PullRequestRelationships.Closes));

        Assert.Equal(expected, string.Join("|", references.Select(reference => reference.Number)));
    }

    [Fact]
    public async Task WorkItemsByCommit_AreTheIssuesTheMessageCloses()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"GET /api/v1/repos/o/r/git/commits/{Hash}?{CommitOptions}", Commit(Hash, "Fix login (#8)\\n\\nCloses o/other#4\\n"))
            .On("GET /api/v1/repos/o/other/issues/4", Issue(4, repository: "o/other"))
            .On($"GET /api/v1/repos/o/r/git/commits/0123?{CommitOptions}", NotFound, HttpStatusCode.NotFound);

        var item = Assert.Single(await workspace.GetWorkItemsByCommitAsync(Hash.ToUpperInvariant(), Token).ToListAsync(Token));

        Assert.Equal("o/other 4", Describe(item));
        Assert.Empty(await workspace.GetWorkItemsByCommitAsync("0123", Token).ToListAsync(Token));
        Assert.Throws<ArgumentException>(() => workspace.GetWorkItemsByCommitAsync("abc", Token));
    }

    [Fact]
    public async Task PullRequestFields_AreRead()
    {
        var pull = await GetPullRequestAsync(Pull(1, """
            ,"draft":true,"state":"closed","closed_at":"2026-01-03T00:00:00Z","labels":[{"name":"l"}],"user":{"login":"u"},
            "head":{"label":"feature/a","ref":"refs/pull/1/head","sha":"head","repo":null}
            """));

        Assert.Equal("o/r", pull.WorkspacePath);
        Assert.Equal("r", pull.Repository);
        Assert.Equal("feature/a", pull.SourceBranch);
        Assert.Equal("main", pull.TargetBranch);
        Assert.Equal("u", pull.Author);
        Assert.Equal(["l"], pull.Labels);
        Assert.Null(pull.Description);
        Assert.True(pull.IsDraft);
        Assert.Equal(PullRequestState.Closed, pull.State);
        Assert.Equal(new DateTime(2026, 01, 03, 00, 00, 00, DateTimeKind.Utc), pull.ClosedAt);
        Assert.Null(pull.MergeCommitHash);
    }

    [Fact]
    public async Task PullRequests_DistinguishMergedFromClosedAndSkipUnreadableOnes()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(
            "GET /api/v1/repos/o/r/pulls?state=closed&limit=50",
            $"[{Pull(3, ",\"state\":\"closed\"")},null,{Pull(2, ",\"state\":\"closed\",\"merged\":true,\"merged_at\":\"2026-01-03T00:00:00Z\",\"merge_commit_sha\":\"abc\"")}]");

        var merged = Assert.Single(await workspace.GetPullRequestsAsync(PullRequestState.Merged, Token).ToListAsync(Token));

        Assert.Equal("2", merged.Id);
        Assert.Equal("abc", merged.MergeCommitHash);
        Assert.NotNull(merged.ClosedAt);
    }

    [Fact]
    public async Task PullRequestsBySourceBranch_IgnoreOtherBranches()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(
            "GET /api/v1/repos/o/r/pulls?state=open&head=feature%2Fa%26b&limit=50", $"[{Pull(3, branch: "feature/a&b")},{Pull(2)}]");

        var pulls = await workspace.GetPullRequestsBySourceBranchAsync("feature/a&b", PullRequestState.Open, Token).ToListAsync(Token);

        Assert.Equal("3", Assert.Single(pulls).Id);
        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsBySourceBranchAsync(string.Empty, cancellationToken: Token));
    }

    [Fact]
    public async Task PullRequestsByCommit_OnlySearchTheOnesThatCanHaveIt()
    {
        const string merged = ",\"merged\":true,\"merged_at\":\"2026-01-05T00:00:00Z\",\"merge_commit_sha\":\"" + Hash + "\"";
        var workspace = await GetWorkspaceAsync();
        string[] all =
        [
            Pull(7, sha: "seven"),
            Pull(6, sha: "six"),
            Pull(5, sha: Hash),
            Pull(4, merged),
            Pull(3, $",\"merge_base\":\"{Hash}\""),
            Pull(2, ",\"state\":\"closed\",\"closed_at\":\"2026-01-01T00:00:00Z\""),
            Pull(1, ",\"merge_base\":\"\""),
        ];
        _server
            .On($"GET /api/v1/repos/o/r/git/commits/{Hash}?{CommitOptions}", Commit(Hash, created: "2026-01-04T00:00:00Z"))
            .On("GET /api/v1/repos/o/r/pulls?state=all&limit=50", $"[{string.Join(",", all)}]")
            .On(
                $"GET /api/v1/repos/o/r/commits?sha=seven&not=base7&{CommitOptions}&limit=50",
                $"[{Commit("seven")}]",
                link: "<https://gitea.com/api/v1/repos/o/r/commits?page=2>; rel=\"next\"")
            .On("GET /api/v1/repos/o/r/commits?page=2", $"[{Commit(Hash)}]")
            .On($"GET /api/v1/repos/o/r/commits?sha=six&not=base6&{CommitOptions}&limit=50", $"[{Commit("six")}]");

        var pulls = await workspace.GetPullRequestsByCommitAsync(Hash, Token).ToListAsync(Token);

        Assert.Equal(["7", "5", "4"], pulls.Select(pull => pull.Id));
    }

    [Fact]
    public async Task PullRequestsByCommit_KeepTheirOrder()
    {
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"GET /api/v1/repos/o/r/git/commits/0123?{CommitOptions}", Commit(Hash))
            .On(
                "GET /api/v1/repos/o/r/pulls?state=all&limit=50",
                $"[{string.Join(",", Enumerable.Range(1, 25).Reverse().Select(number => Pull(number, sha: Hash)))}]")
            .On($"GET /api/v1/repos/o/r/git/commits/abcd?{CommitOptions}", NotFound, HttpStatusCode.NotFound);

        var pulls = await workspace.GetPullRequestsByCommitAsync("0123", Token).ToListAsync(Token);

        Assert.Equal(Enumerable.Range(1, 25).Reverse().Select(number => $"{number}"), pulls.Select(pull => pull.Id));
        Assert.Empty(await workspace.GetPullRequestsByCommitAsync("abcd", Token).ToListAsync(Token));
        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsByCommitAsync("abc", Token));
    }

    [Fact]
    public async Task PullRequestDiscussions_CombineCommentsReviewsAndThreads()
    {
        var pull = await GetPullRequestAsync(Pull(1));
        _server
            .On("GET /api/v1/repos/o/r/issues/1/comments", """[{"body":"plain","user":{"login":"u"},"created_at":"2026-01-05T00:00:00Z"}]""")
            .On("GET /api/v1/repos/o/r/pulls/1/reviews?page=1&limit=50", """
                [{"id":1,"state":"COMMENT","body":"summary","comments_count":2,"submitted_at":"2026-01-04T00:00:00Z"},
                 {"id":2,"state":"APPROVED","body":"","comments_count":0,"submitted_at":"2026-01-04T00:00:00Z"},
                 {"id":3,"state":"PENDING","body":"draft","comments_count":1,"submitted_at":"2026-01-04T00:00:00Z"},
                 {"id":4,"state":"COMMENT","body":"","comments_count":1,"submitted_at":"2026-01-04T00:00:00Z"}]
                """)
            .On("GET /api/v1/repos/o/r/pulls/1/reviews?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/pulls/1/reviews/1/comments", """
                [{"id":10,"body":"question","path":"a.cs","position":5,"original_position":0,"created_at":"2026-01-01T00:00:00Z","resolver":{"login":"u"}},
                 {"id":11,"body":"old line","path":"a.cs","position":0,"original_position":5,"created_at":"2026-01-02T00:00:00Z","resolver":null}]
                """)
            .On("GET /api/v1/repos/o/r/pulls/1/reviews/4/comments", """
                [{"id":12,"body":"answer","path":"a.cs","position":5,"original_position":0,"created_at":"2026-01-03T00:00:00Z","resolver":null}]
                """);

        var discussions = await pull.GetDiscussionsAsync(Token).ToListAsync(Token);

        Assert.Equal(
            ["question|answer", "old line", "summary", "plain"],
            discussions.Select(discussion => string.Join("|", discussion.Comments.Select(comment => comment.Content))));
        Assert.Equal([true, false, null, null], discussions.Select(discussion => discussion.IsResolved));
        Assert.Equal(["a.cs", "a.cs", null, null], discussions.Select(discussion => discussion.FilePath));
        Assert.Equal([5, 5, null, null], discussions.Select(discussion => discussion.Line));
    }

    [Fact]
    public async Task ThreadsOnTheSameLine_AreSeparateWhenGiteaTellsThemApart()
    {
        var pull = await GetPullRequestAsync(Pull(1));
        _server
            .On("GET /api/v1/repos/o/r/issues/1/comments", "[]")
            .On("GET /api/v1/repos/o/r/pulls/1/reviews?page=1&limit=50", """
                [{"id":1,"state":"COMMENT","body":"","comments_count":3,"submitted_at":"2026-01-04T00:00:00Z"}]
                """)
            .On("GET /api/v1/repos/o/r/pulls/1/reviews?page=2&limit=50", "[]")
            .On("GET /api/v1/repos/o/r/pulls/1/reviews/1/comments", """
                [{"id":10,"body":"a","path":"a.cs","position":2,"line":4,"original_line":2,"created_at":"2026-01-01T00:00:00Z","resolver":{"login":"u"}},
                 {"id":11,"body":"b","path":"a.cs","position":2,"line":null,"original_line":2,"created_at":"2026-01-02T00:00:00Z"},
                 {"id":12,"body":"a2","path":"a.cs","position":2,"line":4,"original_line":2,"in_reply_to_id":10,"created_at":"2026-01-03T00:00:00Z"}]
                """);

        var discussions = await pull.GetDiscussionsAsync(Token).ToListAsync(Token);

        Assert.Equal(
            ["a|a2", "b"], discussions.Select(discussion => string.Join("|", discussion.Comments.Select(comment => comment.Content))));
        Assert.Equal([true, false], discussions.Select(discussion => discussion.IsResolved));
        Assert.Equal([4, 2], discussions.Select(discussion => discussion.Line));
    }

    [Fact]
    public async Task WorkItemDiscussions_AreRead()
    {
        var item = await GetWorkItemAsync(Issue(1));
        _server.On("GET /api/v1/repos/o/r/issues/1/comments", """[{"body":"b","user":{"login":"u"},"created_at":"2026-01-04T00:00:00Z"}]""");

        var comment = Assert.Single(Assert.Single(await item.GetDiscussionsAsync(Token).ToListAsync(Token)).Comments);

        Assert.Equal("u: b", $"{comment.Author}: {comment.Content}");
        Assert.Equal(DateTimeKind.Utc, comment.Timestamp.Kind);
    }

    [Fact]
    public async Task MissingScope_IsReported()
    {
        _server.On("GET /api/v1/repos/o/r", """{"message":"token does not have at least one of required scope(s)"}""", HttpStatusCode.Forbidden);

        var exception = await Assert.ThrowsAsync<PlatformException>(() => CreatePlatform().GetWorkspaceAsync("o/r", Token));

        Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
        Assert.Contains("required scope", exception.Message);
    }
}
