using BoardHub.AzureDevOps;
using BoardHub.Core;
using System.Net;
using System.Text.Json;

namespace BoardHub.Tests;

public class AzureDevOpsTests
{
    private const string Batch = "POST /org/_apis/wit/workitemsbatch?api-version=7.1";
    private const string Query = "POST /org/My%20Project/_apis/wit/wiql?$top=200&api-version=7.1";
    private const string Item1 = "GET /org/My%20Project/_apis/wit/workitems/1?$expand=relations&api-version=7.1";
    private const string Comments = "GET /org/My%20Project/_apis/wit/workItems/1/comments?$top=200&order=asc&api-version=7.1-preview.4";
    private const string Types = """
        {"value":[
          {"name":"Epic","states":[{"name":"New","category":"Proposed"},{"name":"Done","category":"Completed"}]},
          {"name":"Product Backlog Item","states":[{"name":"Done","category":"InProgress"},{"name":"Won't do","category":"Removed"}]}]}
        """;

    private readonly StubServer _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Item(int id, string type = "Epic", string state = "New", string relations = "") => $$"""
        {"id":{{id}},"fields":{"System.TeamProject":"My Project","System.WorkItemType":"{{type}}","System.State":"{{state}}","System.Title":"t",
         "System.CreatedBy":{"displayName":"Ann"},"System.CreatedDate":"2026-01-02T03:04:05.67Z","System.Tags":"x; y"},"relations":[{{relations}}]}
        """;

    private static string Relation(string direction, int id) => Link($"System.LinkTypes.Hierarchy-{direction}", id);

    private static string Link(string type, int id) => Link(type, $"https://dev.azure.com/org/_apis/wit/workItems/{id}");

    private static string Link(string type, string url) => $$"""{"rel":"{{type}}","url":"{{url}}"}""";

    private static string List(IEnumerable<string> items) => "{\"value\":[" + string.Join(",", items) + "]}";

    private static string Ids(IEnumerable<int> ids) =>
        "{\"workItems\":[" + string.Join(",", ids.Select(id => "{\"id\":" + id + "}")) + "]}";

    private async Task<IWorkspace> GetWorkspaceAsync()
    {
        _server
            .On("GET /org/_apis/projects/My%20Project?api-version=7.1", """{"name":"My Project"}""")
            .On("GET /org/My%20Project/_apis/wit/workitemtypes?api-version=7.1", Types);
        var platform = new AzureDevOpsPlatform(
            new() { Authentication = new AzureDevOpsPatAuthentication("secret") }, _server.CreateClient);
        return (await platform.GetWorkspaceAsync("org/My Project", Token))!;
    }

    private string LastQuery()
    {
        using var body = JsonDocument.Parse(_server.Requests.Last(request => request.Request == Query).Body!);
        return body.RootElement.GetProperty("query").GetString()!;
    }

    /// <summary>How many work items each request for a batch asked for.</summary>
    private List<int> BatchSizes() =>
    [
        .. _server.Requests.Where(request => request.Request == Batch).Select(request =>
        {
            using var body = JsonDocument.Parse(request.Body!);
            return body.RootElement.GetProperty("ids").GetArrayLength();
        }),
    ];

    [Fact]
    public async Task WorkItems_ContinueBelowLastId()
    {
        var workspace = await GetWorkspaceAsync();
        var firstPage = Enumerable.Range(101, 200).Reverse().ToList();
        var secondPage = Enumerable.Range(1, 100).Reverse().ToList();
        _server.On(Query, Ids(firstPage)).On(Query, Ids(secondPage));
        for (var batch = 0; batch < 5; batch++)
            _server.On(Batch, List(firstPage.Select(id => Item(id))));
        _server.On(Batch, List(secondPage.Select(id => Item(id))));

        var items = await workspace.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token);

        Assert.Equal([.. firstPage, .. secondPage], items.Select(item => int.Parse(item.Id)));
        Assert.Equal([10, 20, 40, 80, 50, 100], BatchSizes());
        Assert.Contains("[System.Id] < 101 ", LastQuery());
        Assert.All(_server.Requests, request => Assert.Equal("Basic OnNlY3JldA==", request.Authorization));
    }

    [Fact]
    public async Task Search_OnlyLoadsAFewItemsForTheFirstResults()
    {
        var workspace = await GetWorkspaceAsync();
        var ids = Enumerable.Range(1, 200).Reverse().ToList();
        _server.On(Query, Ids(ids)).On(Batch, List(ids.Select(id => Item(id))));

        var found = await workspace.SearchWorkItemsAsync("word", cancellationToken: Token).Take(10).ToListAsync(Token);

        Assert.Equal(ids.Take(10), found.Select(item => int.Parse(item.Id)));
        Assert.Equal([10], BatchSizes());
    }

    [Fact]
    public async Task WorkItems_FilterOnStateCategoryPerType()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(Query, Ids([3, 2])).On(Batch, List([Item(3, "Product Backlog Item", "Done"), Item(2, "Epic", "Done")]));

        var closed = await workspace.GetWorkItemsAsync(WorkItemState.Closed, Token).ToListAsync(Token);

        Assert.Equal("2", Assert.Single(closed).Id);
        Assert.Contains("IN ('Done', 'Won''t do')", LastQuery());
    }

    [Fact]
    public async Task Search_RequiresEveryWordAndEscapesThem()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(Query, Ids([2])).On(Batch, List([Item(2, "Epic", "Done")]));

        var found = await workspace.SearchWorkItemsAsync(" \"NHG*  *can't\" - * nhg", WorkItemState.Closed, Token).ToListAsync(Token);

        Assert.Equal("2", Assert.Single(found).Id);
        static string Condition(string word) =>
            $" AND ([System.Title] CONTAINS {word} OR [System.Description] CONTAINS WORDS {word}"
            + $" OR [Microsoft.VSTS.Common.AcceptanceCriteria] CONTAINS WORDS {word} OR [Microsoft.VSTS.TCM.ReproSteps] CONTAINS WORDS {word})";
        Assert.Contains($"IN ('Done', 'Won''t do'){Condition("'NHG'")}{Condition("'can''t'")} ORDER BY", LastQuery());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \"-\" ")]
    public async Task SearchWithoutWords_IsRejected(string text)
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Throws<ArgumentException>(() => workspace.SearchWorkItemsAsync(text, cancellationToken: Token));
    }

    [Fact]
    public async Task WorkItemFields_AreRead()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(Item1, """
            {"id":1,"fields":{"System.TeamProject":"My Project","System.Reason":"Duplicate","System.IterationPath":"My Project\\Sprint 1",
             "System.AreaPath":"My Project\\Team","Microsoft.VSTS.Common.Priority":2}}
            """);

        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.Equal("Duplicate", item.StateReason);
        Assert.Equal(@"My Project\Sprint 1", item.Iteration);
        Assert.Equal([@"My Project\Team"], item.Areas);
        Assert.Equal("2", item.Priority);
    }

    [Theory]
    [InlineData("d", "", " ", "d")]
    [InlineData("", "r", "", "<h2>Repro Steps</h2>\n\nr")]
    [InlineData("d", "r", "a", "d\n\n<h2>Repro Steps</h2>\n\nr\n\n<h2>Acceptance Criteria</h2>\n\na")]
    [InlineData("", "", "", null)]
    public async Task Description_IncludesReproductionStepsAndAcceptanceCriteria(
        string description, string steps, string criteria, string? expected)
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(Item1, $$"""
            {"id":1,"fields":{"System.TeamProject":"My Project","System.Description":"{{description}}",
             "Microsoft.VSTS.TCM.ReproSteps":"{{steps}}","Microsoft.VSTS.Common.AcceptanceCriteria":"{{criteria}}"}
            }
            """);

        Assert.Equal(expected, (await workspace.GetWorkItemAsync("1", Token))!.Description);
    }

    [Fact]
    public async Task MissingWorkItemFields_AreNull()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(Item1, Item(1));

        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.All([item.StateReason, item.Iteration, item.Priority, item.Description], Assert.Null);
        Assert.Empty(item.Areas);
    }

    [Fact]
    public async Task WorkItemsByCommit_SearchEveryEnabledRepositoryInBatches()
    {
        const string hash = "0123456789abcdef0123456789abcdef01234567";
        const string links = "POST /org/P/_apis/wit/artifacturiquery?api-version=7.1";
        var repositories = Enumerable.Range(1, 201).Select(id => $$"""{"id":"r{{id}}"}""").Append("""{"id":"off","isDisabled":true}""");
        _server
            .On("GET /org/_apis/projects/P?api-version=7.1", """{"id":"guid","name":"P"}""")
            .On("GET /org/P/_apis/git/repositories?api-version=7.1", List(repositories))
            .On(links, """{"artifactUrisQueryResult":{"vstfs:///a":[{"id":3},{"id":2}],"vstfs:///b":[]}}""")
            .On(links, """{"artifactUrisQueryResult":{"vstfs:///c":[{"id":3}]}}""")
            .On("GET /org/My%20Project/_apis/wit/workitemtypes?api-version=7.1", Types)
            .On(Batch, List([Item(2), Item(3)]));

        var workspace = (await new AzureDevOpsPlatform(
            new() { Authentication = new AzureDevOpsPatAuthentication("secret") }, _server.CreateClient).GetWorkspaceAsync("org/P", Token))!;
        var items = await workspace.GetWorkItemsByCommitAsync(hash.ToUpperInvariant(), Token).ToListAsync(Token);

        Assert.Equal(["3", "2"], items.Select(item => item.Id));
        var bodies = _server.Requests.Where(request => request.Request == links).Select(request => request.Body!).ToList();
        Assert.Equal($$"""{"artifactUris":["vstfs:///Git/Commit/guid%2Fr201%2F{{hash}}"]}""", bodies[1]);
        Assert.DoesNotContain("off", bodies[0] + bodies[1]);
    }

    [Fact]
    public async Task WorkItemsByCommit_RequireFullSha1Hash()
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Throws<ArgumentException>(() => workspace.GetWorkItemsByCommitAsync("0123abc", Token));
    }

    [Fact]
    public async Task PullRequestsBySourceBranch_FilterOnRef()
    {
        static string Pull(int id, string status) => $$"""
            {"pullRequestId":{{id}},"title":"p","status":"{{status}}","creationDate":"2026-01-01T00:00:00Z","lastMergeCommit":{"commitId":"abc"},
             "sourceRefName":"refs/heads/feature/a&b","targetRefName":"refs/heads/main","repository":{"id":"guid","name":"repo"}
            }
            """;
        const string pulls = "GET /org/My%20Project/_apis/git/pullrequests?searchCriteria.status";
        const string filter = "searchCriteria.sourceRefName=refs%2Fheads%2Ffeature%2Fa%26b&$top=100&$skip=0&api-version=7.1";
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"{pulls}=all&{filter}", List([Pull(7, "active"), Pull(6, "completed"), Pull(5, "abandoned")]))
            .On($"{pulls}=active&{filter}", List([Pull(7, "active")]));

        var all = await workspace.GetPullRequestsBySourceBranchAsync("feature/a&b", cancellationToken: Token).ToListAsync(Token);
        var open = await workspace.GetPullRequestsBySourceBranchAsync("feature/a&b", PullRequestState.Open, Token).ToListAsync(Token);

        Assert.Equal([null, "abc", null], all.Select(pull => pull.MergeCommitHash));
        Assert.Equal("7", Assert.Single(open).Id);
        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsBySourceBranchAsync(" ", cancellationToken: Token));
    }

    [Fact]
    public async Task Hierarchy_KeepsOrderAndOmitsUnreadableItems()
    {
        var workspace = await GetWorkspaceAsync();
        string[] relations = [Relation("Forward", 9), Relation("Forward", 8), Relation("Forward", 7), Relation("Reverse", 4)];
        _server
            .On(Item1, Item(1, relations: string.Join(",", relations)))
            .On(Batch, List([Item(8, "Product Backlog Item"), "null", Item(9), Item(4)]));

        var item = (await workspace.GetWorkItemAsync("1", Token))!;
        var links = await item.GetLinkedWorkItemsAsync(~WorkItemRelationships.Mentioned, Token).ToListAsync(Token);

        Assert.Equal(["9: Child", "8: Child", "4: Parent"], links.Select(link => $"{link.WorkItem.Id}: {link.Relationships}"));
        Assert.Equal(WorkItemKind.Story, links[1].WorkItem.Kind);
        Assert.Equal(["x", "y"], item.Labels);
        Assert.Equal("Ann", item.Author);
        Assert.Equal("https://dev.azure.com/org/My%20Project/_workitems/edit/1", item.Url.AbsoluteUri);
    }

    [Fact]
    public async Task LinkedWorkItems_AreAllLinksWithinTheOrganization()
    {
        var workspace = await GetWorkspaceAsync();
        string[] relations =
        [
            Relation("Forward", 9),
            Relation("Reverse", 4),
            Link("System.LinkTypes.Related", 8),
            Link("System.LinkTypes.Dependency-Forward", 3),
            Link("System.LinkTypes.Duplicate-Reverse", 8),
            Link("Contoso.LinkTypes.Custom", 6),
            Link("Microsoft.VSTS.Common.TestedBy-Forward", 10),
            Link("Microsoft.VSTS.Common.Affects-Forward", 11),
            Link("Microsoft.VSTS.TestCase.SharedStepReferencedBy-Reverse", 12),
            Link("System.LinkTypes.Remote.Related", "https://dev.azure.com/other/_apis/wit/workItems/5"),
            Link("ArtifactLink", "vstfs:///Git/PullRequestId/p%2fr%2f7"),
            Link("AttachedFile", "https://dev.azure.com/org/_apis/wit/attachments/098a279a"),
            Link("Hyperlink", "https://example.com/"),
        ];
        _server
            .On(Item1, Item(1, relations: string.Join(",", relations)))
            .On(Comments, """{"comments":[{"text":"<div>like <a href=\"https://dev.azure.com/org/My%20Project/_workitems/edit/8\">#8</a>, #1 and !7</div>"}]}""")
            .On(Batch, List([.. new[] { 3, 4, 6, 8, 9, 10, 11, 12 }.Select(id => Item(id))]));

        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.Equal(
            ["9: Child", "4: Parent", "8: Original, Mentioned, Related", "3: Blocked", "6: Related", "10: Test", "11: Affected", "12: Used"],
            (await item.GetLinkedWorkItemsAsync(cancellationToken: Token).ToListAsync(Token)).Select(link => $"{link.WorkItem.Id}: {link.Relationships}"));
        Assert.Contains("\"ids\":[9,4,8,3,6,10,11,12]", _server.Requests.Last().Body);
    }

    [Theory]
    [InlineData("#1, (#2) !3 see #4.", "1|2|3!|4")]
    [InlineData("<p style=\"color:#123456\">it&#39;s <a href=\"https://dev.azure.com/org/p/_workitems/edit/5\">#5</a></p>", "5|5")]
    [InlineData("https://dev.azure.com/org/p/_git/r/pullrequest/6?_a=files https://dev.azure.com/other/p/_workitems/edit/7", "6!")]
    [InlineData("AB#1 `#2` [text](#3) #4a", "")]
    public void References_CanBeHtmlOrMarkdown(string text, string expected)
    {
        var references = AzureDevOpsLinks.FindReferences(text, new Uri("https://dev.azure.com/org"));

        Assert.Equal(expected, string.Join("|", references.Select(reference => $"{reference.Id}{(reference.IsPullRequest ? "!" : string.Empty)}")));
    }

    [Fact]
    public async Task WithoutAuthentication_LinksAreReadFromTheProject()
    {
        string[] relations = [Relation("Reverse", 4), Link("ArtifactLink", "vstfs:///Git/PullRequestId/p%2fr%2f7")];
        _server
            .On("GET /org/_apis/projects/My%20Project?api-version=7.1", """{"name":"My Project"}""")
            .On("GET /org/My%20Project/_apis/wit/workitemtypes?api-version=7.1", Types)
            .On(Item1, Item(1, relations: string.Join(",", relations)))
            .On("POST /org/My%20Project/_apis/wit/workitemsbatch?api-version=7.1", List([Item(4)]))
            .On("GET /org/My%20Project/_apis/git/pullrequests/7?api-version=7.1", """{"message":"TF401180"}""", HttpStatusCode.NotFound);
        var workspace = (await new AzureDevOpsPlatform(null, _server.CreateClient).GetWorkspaceAsync("org/My Project", Token))!;
        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.Equal(["org/My Project 4: Parent"], await item.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token).DescribeAsync());
        Assert.Empty(await item.GetPullRequestsAsync(PullRequestRelationships.Linked, Token).DescribeAsync());
    }

    [Fact]
    public async Task WorkItemPullRequests_CrossProjectsAndOmitUnreadableOnes()
    {
        static string Pull(int id, string project) => $$"""
            {"pullRequestId":{{id}},"title":"p","status":"completed","creationDate":"2026-01-01T00:00:00Z",
             "sourceRefName":"refs/heads/x","targetRefName":"refs/heads/main",
             "repository":{"id":"guid","name":"repo","project":{"id":"guid","name":"{{project}}"} }
            }
            """;
        const string pulls = "GET /org/_apis/git/pullrequests";
        var workspace = await GetWorkspaceAsync();
        string[] relations =
        [
            Link("ArtifactLink", "vstfs:///Git/PullRequestId/p%2fr%2f6"),
            Link("ArtifactLink", "vstfs:///Git/PullRequestId/p%2Fr%2F7"),
            Link("ArtifactLink", "vstfs:///Git/PullRequestId/p%2Fr%2F8"),
            Link("ArtifactLink", "vstfs:///Git/Commit/p%2Fr%2F0123456789abcdef"),
            Link("ArtifactLink", "vstfs:///GitHub/PullRequest/guid%2F9"),
            Link("System.LinkTypes.Related", 5),
        ];
        _server
            .On(Item1, Item(1, relations: string.Join(",", relations)))
            .On(Comments, """{"comments":[{"text":"broken by !8"}]}""")
            .On($"{pulls}/6?api-version=7.1", Pull(6, "My Project"))
            .On($"{pulls}/7?api-version=7.1", """{"message":"TF401180"}""", HttpStatusCode.NotFound)
            .On($"{pulls}/8?api-version=7.1", Pull(8, "Other"))
            .On("GET /org/Other/_apis/git/repositories/guid/pullRequests/8/workitems?api-version=7.1", """{"value":[{"id":"3"}]}""")
            .On("GET /org/Other/_apis/git/repositories/guid/pullRequests/8/threads?api-version=7.1", """
                {"value":[{"comments":[{"content":"for #3 and #5","commentType":"text"},{"content":"#91","commentType":"system"}]},
                          {"isDeleted":true,"comments":[{"content":"#92"}]}]}
                """)
            .On(Batch, List([Item(3), Item(5)]));

        var item = (await workspace.GetWorkItemAsync("1", Token))!;
        var linked = await item.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token);

        Assert.Equal(
            ["org/Other 8: MentionedBy, Linked", "org/My Project 6: Linked"],
            linked.Select(link => $"{link.PullRequest.WorkspacePath} {link.PullRequest.Id}: {link.Relationships}"));
        Assert.Equal("https://dev.azure.com/org/Other/_git/repo/pullrequest/8", linked[0].PullRequest.Url.AbsoluteUri);
        Assert.Equal(
            ["org/My Project 3: Mentions, Linked", "org/My Project 5: Mentions"],
            await linked[0].PullRequest.GetWorkItemsAsync(cancellationToken: Token).DescribeAsync());
    }

    [Fact]
    public async Task WorkItemWithoutLinks_NeedsNoFurtherRequests()
    {
        var workspace = await GetWorkspaceAsync();
        _server.On(Item1, """{"id":1,"fields":{"System.TeamProject":"My Project"}}""");

        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.Empty(await item.GetLinkedWorkItemsAsync(~WorkItemRelationships.Mentioned, Token).ToListAsync(Token));
        Assert.Empty(await item.GetPullRequestsAsync(PullRequestRelationships.Linked, Token).ToListAsync(Token));
    }

    [Fact]
    public async Task WorkItemDiscussions_FollowContinuationToken()
    {
        const string comments = "GET /org/My%20Project/_apis/wit/workItems/1/comments?$top=200&order=asc";
        var workspace = await GetWorkspaceAsync();
        _server
            .On(Item1, Item(1))
            .On($"{comments}&api-version=7.1-preview.4", """{"comments":[{"text":"a","createdDate":"2026-01-01T00:00:00Z"}],"continuationToken":"n="}""")
            .On($"{comments}&continuationToken=n%3D&api-version=7.1-preview.4", """{"comments":[{"text":"b","createdDate":"2026-01-02T00:00:00Z"}]}""");

        var item = (await workspace.GetWorkItemAsync("1", Token))!;
        var discussions = await item.GetDiscussionsAsync(Token).ToListAsync(Token);

        Assert.Equal(["a", "b"], discussions.Select(discussion => Assert.Single(discussion.Comments).Content));
    }

    [Fact]
    public async Task PullRequests_LoadTruncatedDescriptionsAndThreads()
    {
        static string Pull(int descriptionLength) => $$"""
            {"pullRequestId":6,"title":"p","description":"{{new string('d', descriptionLength)}}","status":"completed","creationDate":"2026-01-01T00:00:00Z",
             "sourceRefName":"refs/heads/feature/x","targetRefName":"refs/heads/main","repository":{"id":"guid","name":"repo"}
            }
            """;
        const string git = "GET /org/My%20Project/_apis/git";
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"{git}/pullrequests?searchCriteria.status=completed&$top=100&$skip=0&api-version=7.1", List([Pull(400)]))
            .On($"{git}/pullrequests/6?api-version=7.1", Pull(500))
            .On($"{git}/repositories/guid/pullRequests/6/threads?api-version=7.1", """
                {"value":[
                  {"comments":[{"commentType":"system","content":"voted","publishedDate":"2026-01-01T00:00:00Z"}]},
                  {"status":"fixed","threadContext":{"filePath":"/a.cs","rightFileStart":{"line":3}},
                   "comments":[{"commentType":"text","content":"fix","publishedDate":"2026-01-01T00:00:00Z"}]}]}
                """);

        var pull = Assert.Single(await workspace.GetPullRequestsAsync(PullRequestState.Merged, Token).ToListAsync(Token));
        var discussion = Assert.Single(await pull.GetDiscussionsAsync(Token).ToListAsync(Token));

        Assert.Equal(500, pull.Description!.Length);
        Assert.Equal("feature/x", pull.SourceBranch);
        Assert.Equal("main", pull.TargetBranch);
        Assert.Equal(PullRequestState.Merged, pull.State);
        Assert.True(discussion.IsResolved);
        Assert.Equal("a.cs", discussion.FilePath);
        Assert.Equal(3, discussion.Line);
    }

    [Fact]
    public async Task PullRequestsByCommit_SearchEveryEnabledRepositoryAndLeadToWorkItems()
    {
        static string Pull(int id, string repository) => $$"""
            {"pullRequestId":{{id}},"title":"p","status":"completed","creationDate":"2026-01-01T00:00:00Z",
             "sourceRefName":"refs/heads/x","targetRefName":"refs/heads/main","repository":{"id":"{{repository}}","name":"{{repository}}"}
            }
            """;
        const string hash = "0123456789abcdef0123456789abcdef01234567";
        const string repositories = "/org/My%20Project/_apis/git/repositories";
        var workspace = await GetWorkspaceAsync();
        _server
            .On($"GET {repositories}?api-version=7.1", """{"value":[{"id":"a"},{"id":"b"},{"id":"off","isDisabled":true}]}""")
            .On($"POST {repositories}/a/pullrequestquery?api-version=7.1", """{"results":[{},{}]}""", HttpStatusCode.Created)
            .On(
                $"POST {repositories}/b/pullrequestquery?api-version=7.1",
                $$"""{"results":[{"{{hash}}":[{{Pull(6, "b")}},{{Pull(8, "b")}}]},{"{{hash}}":[{{Pull(6, "b")}}]}]}""",
                HttpStatusCode.Created)
            .On($"GET {repositories}/b/pullRequests/8/workitems?api-version=7.1", """{"value":[{"id":"3"},{"id":"2"}]}""")
            .On(Batch, List([Item(2), Item(3)]))
            .On($"GET {repositories}/b/pullRequests/6/workitems?api-version=7.1", """{"value":[]}""");

        var pulls = await workspace.GetPullRequestsByCommitAsync(hash, Token).ToListAsync(Token);

        Assert.Equal(["8", "6"], pulls.Select(pull => pull.Id));
        Assert.Equal(["3", "2"], (await pulls[0].GetWorkItemsAsync(PullRequestRelationships.Linked, Token).ToListAsync(Token)).Select(link => link.WorkItem.Id));
        Assert.Empty(await pulls[1].GetWorkItemsAsync(PullRequestRelationships.Linked, Token).ToListAsync(Token));
        Assert.Equal(
            $$"""{"queries":[{"type":"commit","items":["{{hash}}"]},{"type":"lastMergeCommit","items":["{{hash}}"]}]}""",
            _server.Requests.First(request => request.Request.Contains("pullrequestquery")).Body);
    }

    [Fact]
    public async Task PullRequestsByCommit_RequireFullSha1Hash()
    {
        var workspace = await GetWorkspaceAsync();

        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsByCommitAsync("0123abc", Token));
        Assert.Throws<ArgumentException>(() => workspace.GetPullRequestsByCommitAsync(new string('a', 64), Token));
    }

    [Fact]
    public async Task RepositoryWorkspace_HasOwnPullRequestsAndWorkItemsOfProject()
    {
        static string Pull(int id, string repository) => $$"""
            {"pullRequestId":{{id}},"title":"p","status":"active","creationDate":"2026-01-01T00:00:00Z",
             "sourceRefName":"refs/heads/x","targetRefName":"refs/heads/main","repository":{"id":"{{repository}}","name":"{{repository}}"}
            }
            """;
        const string hash = "0123456789abcdef0123456789abcdef01234567";
        const string git = "/org/My%20Project/_apis/git";
        _server
            .On($"GET {git}/repositories/my%20repo?api-version=7.1", """{"id":"guid","name":"My Repo","project":{"id":"project","name":"My Project","description":"d"}}""")
            .On("POST /org/My%20Project/_apis/wit/artifacturiquery?api-version=7.1", """{"artifactUrisQueryResult":{"vstfs:///a":[]}}""")
            .On("GET /org/My%20Project/_apis/wit/workitemtypes?api-version=7.1", Types)
            .On($"GET {git}/repositories/guid/pullrequests?searchCriteria.status=all&$top=100&$skip=0&api-version=7.1", List([Pull(6, "guid")]))
            .On($"GET {git}/pullrequests/6?api-version=7.1", Pull(6, "guid"))
            .On($"GET {git}/pullrequests/7?api-version=7.1", Pull(7, "other"))
            .On($"POST {git}/repositories/guid/pullrequestquery?api-version=7.1", $$"""{"results":[{"{{hash}}":[{{Pull(6, "guid")}}]}]}""")
            .On(Item1, Item(1));

        var workspace = (await new AzureDevOpsPlatform(null, _server.CreateClient).GetWorkspaceAsync("org/My Project/my repo", Token))!;

        Assert.Equal("org/My Project/My Repo", workspace.Path);
        Assert.Equal("My Repo", workspace.Name);
        Assert.Null(workspace.Description);
        Assert.Equal("https://dev.azure.com/org/My%20Project/_git/My%20Repo", workspace.Url.AbsoluteUri);
        Assert.Equal("6", Assert.Single(await workspace.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token)).Id);
        Assert.Equal("org/My Project", (await workspace.GetPullRequestAsync("6", Token))!.WorkspacePath);
        Assert.Null(await workspace.GetPullRequestAsync("7", Token));
        Assert.Equal("6", Assert.Single(await workspace.GetPullRequestsByCommitAsync(hash, Token).ToListAsync(Token)).Id);
        Assert.Equal("org/My Project", (await workspace.GetWorkItemAsync("1", Token))!.WorkspacePath);
        Assert.Empty(await workspace.GetWorkItemsByCommitAsync(hash, Token).ToListAsync(Token));
        Assert.Equal($$"""{"artifactUris":["vstfs:///Git/Commit/project%2Fguid%2F{{hash}}"]}""", _server.Requests.Last().Body);
    }

    [Fact]
    public async Task RepositoryWorkspace_IsNullWhenMissing()
    {
        _server.On("GET /org/p/_apis/git/repositories/r?api-version=7.1", """{"message":"TF401019"}""", HttpStatusCode.NotFound);

        Assert.Null(await new AzureDevOpsPlatform(null, _server.CreateClient).GetWorkspaceAsync("org/p/r", Token));
    }

    [Theory]
    [InlineData("org")]
    [InlineData("org/p/")]
    [InlineData("org/p/..")]
    [InlineData("org/p/r/x")]
    public async Task InvalidWorkspacePath_IsRejected(string path)
    {
        var platform = new AzureDevOpsPlatform(null, _server.CreateClient);

        await Assert.ThrowsAsync<ArgumentException>(() => platform.GetWorkspaceAsync(path, Token));

        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task WithoutAuthentication_RequestsAreAnonymous()
    {
        _server.On("GET /org/_apis/projects/p?api-version=7.1", """{"name":"p"}""");

        Assert.NotNull(await new AzureDevOpsPlatform(null, _server.CreateClient).GetWorkspaceAsync("org/p", Token));
        Assert.Null(Assert.Single(_server.Requests).Authorization);
    }

    [Theory]
    [InlineData("https://devops.example/tfs")]
    [InlineData("https://devops.example/tfs/")]
    public async Task Server_CanLiveBelowAPath(string address)
    {
        const string collection = "/tfs/DefaultCollection";
        var parent = Link("System.LinkTypes.Hierarchy-Reverse", $"https://devops.example{collection}/_apis/wit/workItems/4");
        _server
            .On($"GET {collection}/_apis/projects/My%20Project?api-version=7.1", """{"name":"My Project"}""")
            .On($"GET {collection}/My%20Project/_apis/wit/workitems/1?$expand=relations&api-version=7.1", Item(1, relations: parent))
            .On($"GET {collection}/My%20Project/_apis/wit/workitemtypes?api-version=7.1", Types)
            .On($"POST {collection}/_apis/wit/workitemsbatch?api-version=7.1", List([Item(4)]));
        var platform = new AzureDevOpsPlatform(
            new() { BaseAddress = new Uri(address), Authentication = new AzureDevOpsPatAuthentication("secret") }, _server.CreateClient);

        var workspace = (await platform.GetWorkspaceAsync("DefaultCollection/My Project", Token))!;
        var item = (await workspace.GetWorkItemAsync("1", Token))!;

        Assert.Equal("DefaultCollection/My Project", workspace.Path);
        Assert.Equal("https://devops.example/tfs/DefaultCollection/My%20Project", workspace.Url.AbsoluteUri);
        Assert.Equal("https://devops.example/tfs/DefaultCollection/My%20Project/_workitems/edit/1", item.Url.AbsoluteUri);
        Assert.Equal("4", Assert.Single(await item.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token).ToListAsync(Token)).WorkItem.Id);
    }

    [Fact]
    public void InvalidAddress_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new AzureDevOpsPlatform(new() { BaseAddress = new Uri("ftp://devops.example") }));
        Assert.Throws<ArgumentException>(() => new AzureDevOpsPlatform(new() { BaseAddress = new Uri("devops.example", UriKind.Relative) }));
    }

    [Theory]
    [InlineData(HttpStatusCode.Found,"https://login.example/")]
    [InlineData(HttpStatusCode.NonAuthoritativeInformation, null)]
    public async Task SignInPage_IsReportedAsFailure(HttpStatusCode status, string? location)
    {
        _server.On("GET /org/_apis/projects/p?api-version=7.1", "<html>", status, location: location, type: "text/html");
        var platform = new AzureDevOpsPlatform(
            new() { Authentication = new AzureDevOpsPatAuthentication("expired") }, _server.CreateClient);

        var exception = await Assert.ThrowsAsync<PlatformException>(() => platform.GetWorkspaceAsync("org/p", Token));

        Assert.Contains("credentials", exception.Message);
        Assert.Single(_server.Requests);
    }
}
