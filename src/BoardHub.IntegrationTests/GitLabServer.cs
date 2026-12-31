using BoardHub.GitLab;
using DotNet.Testcontainers.Builders;
using System.Text.Json;

namespace BoardHub.IntegrationTests;

/// <summary>The Community Edition of GitLab, which has no epics.</summary>
public sealed class GitLabServer : SelfHostedServer
{
    /// <summary>Only exists inside the container, so it is no secret.</summary>
    private const string AdminToken = "glpat-boardhub-integration-tests";

    /// <summary>A task below the open item.</summary>
    public string ChildItem { get; private set; } = string.Empty;

    /// <summary>The path of a second project. Its items are an original, a closed duplicate of that, and a clone of the original.</summary>
    public string OtherWorkspacePath { get; private set; } = string.Empty;

    protected override string Image => "gitlab/gitlab-ce:19.7.0-ce.0";

    protected override string Name => "boardhub-gitlab";

    protected override int ContainerPort => 80;

    protected override int ReusePort => 18080;

    protected override string ReadyPath => "/users/sign_in";

    public override IPlatform CreatePlatform(string? token, IPlatformRequestCache? cache = null) => new GitLabPlatform(new()
    {
        BaseAddress = BaseAddress,
        Authentication = token is null ? null : new GitLabPatAuthentication(token),
        Cache = cache,
    });

    // Leaves out what the tests don't use, to start faster and with less memory.
    protected override ContainerBuilder Configure(ContainerBuilder builder) => builder
        .WithEnvironment("GITLAB_OMNIBUS_CONFIG", $"""
            external_url '{BaseAddress.AbsoluteUri.TrimEnd('/')}'
            nginx['listen_port'] = {ContainerPort}
            puma['worker_processes'] = 0
            sidekiq['concurrency'] = 5
            prometheus_monitoring['enable'] = false
            gitlab_kas['enable'] = false
            """)
        .WithCreateParameterModifier(parameters => parameters.HostConfig!.ShmSize = 256 * 1024 * 1024);

    protected override async Task<Scenario> SeedAsync(CancellationToken cancellationToken)
    {
        await SignInAsync(cancellationToken);
        var user = await GetAsync("api/v4/user", cancellationToken);
        var userId = user.GetProperty("id").GetInt64();
        var expiry = TimeProvider.System.GetUtcNow().AddDays(7).ToString("yyyy-MM-dd");
        var token = await PostAsync(
            $"api/v4/users/{userId}/personal_access_tokens",
            new { name = "reader", scopes = new[] { "read_api" }, expires_at = expiry },
            cancellationToken);

        var groupName = $"group-{Guid.NewGuid():N}";
        var group = await PostAsync("api/v4/groups", new { name = groupName, path = groupName }, cancellationToken);
        var subgroup = await PostAsync(
            "api/v4/groups", new { name = "subgroup", path = "subgroup", parent_id = group.GetProperty("id").GetInt64() }, cancellationToken);
        var project = await PostAsync(
            "api/v4/projects",
            new
            {
                name = Scenario.ProjectName,
                description = Scenario.ProjectDescription,
                namespace_id = subgroup.GetProperty("id").GetInt64(),
                visibility = "private",
                initialize_with_readme = true,
                default_branch = Scenario.TargetBranch,
            },
            cancellationToken);
        var path = project.GetProperty("path_with_namespace").GetString()!;
        var api = $"api/v4/projects/{project.GetProperty("id").GetInt64()}";

        var milestone = await PostAsync($"{api}/milestones", new { title = Scenario.Milestone }, cancellationToken);
        var openItem = await PostAsync(
            $"{api}/issues",
            new
            {
                title = Scenario.OpenItemTitle,
                description = Scenario.OpenItemDescription,
                labels = Scenario.Label,
                assignee_ids = new[] { userId },
                milestone_id = milestone.GetProperty("id").GetInt64(),
            },
            cancellationToken);
        var openItemId = Number(openItem);
        await PostAsync($"{api}/issues/{openItemId}/notes", new { body = Scenario.ItemComment }, cancellationToken);

        var closedItemId = Number(await PostAsync($"{api}/issues", new { title = Scenario.ClosedItemTitle }, cancellationToken));
        await SendAsync(HttpMethod.Put, $"{api}/issues/{closedItemId}", new { state_event = "close" }, cancellationToken);
        for (var i = 0; i < Scenario.FillerCount; i++)
            await PostAsync($"{api}/issues", new { title = Scenario.FillerTitle }, cancellationToken);

        ChildItem = await CreateChildAsync(path, openItem.GetProperty("id").GetInt64(), cancellationToken);
        var relatedItemId = Number(await PostAsync($"{api}/issues", new { title = "Related", description = $"Like #{openItemId}" }, cancellationToken));
        await PostAsync(
            $"{api}/issues/{openItemId}/links",
            new { target_project_id = project.GetProperty("id").GetInt64(), target_issue_iid = relatedItemId },
            cancellationToken);

        await SeedOtherProjectAsync(subgroup.GetProperty("id").GetInt64(), cancellationToken);

        var (mergedPullId, _) = await CreatePullAsync(
            api, Scenario.MergedPullBranch, "typo.txt", "Fix a typo", new { title = Scenario.MergedPullTitle }, cancellationToken);
        var merged = await SendAsync(HttpMethod.Put, $"{api}/merge_requests/{mergedPullId}/merge", new { }, cancellationToken);

        var (openPullId, commitHash) = await CreatePullAsync(
            api,
            Scenario.OpenPullBranch,
            Scenario.FileName,
            $"Cache sessions\n\nCloses #{openItemId}",
            new { title = $"Draft: {Scenario.OpenPullTitle}", description = $"Closes #{openItemId}", labels = Scenario.Label },
            cancellationToken);
        await CommentOnLineAsync($"{api}/merge_requests/{openPullId}", cancellationToken);

        // GitLab links merge requests to issues and commits in the background. The jobs for the push and for the new merge request both
        // store the closed issues, and when they overlap, the same link stays there twice.
        await WaitForAsync(
            () => QueryAsync(
                """
                query($path: ID!, $number: String!) {
                  namespace(fullPath: $path) {
                    workItem(iid: $number) { features { development { closingMergeRequests { nodes { id } } } } }
                  }
                }
                """,
                new { path, number = openItemId },
                cancellationToken),
            data => data.GetProperty("namespace").GetProperty("workItem").GetProperty("features").GetProperty("development")
                .GetProperty("closingMergeRequests").GetProperty("nodes").GetArrayLength() > 0,
            cancellationToken);
        // TEMPORARY-DUPLICATE
        var temp = await Container.ExecAsync(
            [
                "gitlab-psql", "-c",
                "INSERT INTO merge_requests_closing_issues (merge_request_id, issue_id, created_at, updated_at, from_mr_description, project_id, link_type) "
                + "SELECT merge_request_id, issue_id, created_at, updated_at, from_mr_description, project_id, link_type "
                + "FROM merge_requests_closing_issues WHERE link_type = 0 RETURNING id, merge_request_id, issue_id",
            ],
            cancellationToken);
        await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "boardhub-dup.txt"),$"{temp.ExitCode} {temp.Stdout} {temp.Stderr}", cancellationToken);
        await WaitForAsync(
            () => GetAsync($"{api}/issues/{openItemId}/notes?per_page=100", cancellationToken),
            notes => notes.EnumerateArray().Any(note => note.GetProperty("body").GetString() == $"mentioned in issue #{relatedItemId}"),
            cancellationToken);
        await WaitForAsync(
            () => GetAsync($"{api}/repository/commits/{commitHash}/merge_requests", cancellationToken),
            pulls => pulls.GetArrayLength() == 1,
            cancellationToken);

        return new()
        {
            WorkspacePath = path,
            Username = user.GetProperty("username").GetString()!,
            Token = token.GetProperty("token").GetString()!,
            OpenItem = openItemId,
            ClosedItem = closedItemId,
            RelatedItem = relatedItemId,
            OpenPull = openPullId,
            MergedPull = mergedPullId,
            CommitHash = commitHash,
            MergeCommitHash = merged.GetProperty("merge_commit_sha").GetString()!,
        };
    }

    private async Task SeedOtherProjectAsync(long groupId, CancellationToken cancellationToken)
    {
        var project = await PostAsync(
            "api/v4/projects", new { name = "other", namespace_id = groupId, visibility = "private" }, cancellationToken);
        OtherWorkspacePath = project.GetProperty("path_with_namespace").GetString()!;
        var issues = $"api/v4/projects/{project.GetProperty("id").GetInt64()}/issues";
        var original = Number(await PostAsync(issues, new { title = "Original" }, cancellationToken));
        var duplicate = Number(await PostAsync(issues, new { title = "Duplicate" }, cancellationToken));
        await SendAsync(HttpMethod.Post, $"{issues}/{duplicate}/notes", new { body = $"/duplicate #{original}" }, cancellationToken);
        await PostAsync($"{issues}/{original}/clone", new { to_project_id = project.GetProperty("id").GetInt64() }, cancellationToken);
    }

    private static string Number(JsonElement item) => item.GetProperty("iid").GetInt64().ToString();

    /// <summary>GitLab has no API to create the first token, only a console, which takes a while to start.</summary>
    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        Authenticate(AdminToken);
        if (await CanGetAsync("api/v4/user", cancellationToken))
            return;

        var result = await Container.ExecAsync(
            [
                "gitlab-rails",
                "runner",
                $"""
                token = User.find_by_username('root').personal_access_tokens.build(
                  name: 'admin', scopes: ['api'], expires_at: 364.days.from_now)
                token.set_token('{AdminToken}')
                token.save!
                """,
            ],
            cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"Creating a token failed: {result.Stderr}");
    }

    /// <summary>Adds a file on a new branch and opens a merge request for it that is ready to be merged.</summary>
    private async Task<(string Id, string CommitHash)> CreatePullAsync(
        string api, string branch, string file, string message, object fields, CancellationToken cancellationToken)
    {
        var commit = await PostAsync(
            $"{api}/repository/commits",
            new
            {
                branch,
                start_branch = Scenario.TargetBranch,
                commit_message = message,
                actions = new[] { new { action = "create", file_path = file, content = Scenario.FileContent } },
            },
            cancellationToken);

        var body = JsonSerializer.SerializeToNode(fields)!;
        body["source_branch"] = branch;
        body["target_branch"] = Scenario.TargetBranch;
        var id = Number(await PostAsync($"{api}/merge_requests", body, cancellationToken));

        await WaitForAsync(
            () => GetAsync($"{api}/merge_requests/{id}", cancellationToken),
            pull => pull.GetProperty("detailed_merge_status").GetString() is "mergeable" or "draft_status",
            cancellationToken);
        return (id, commit.GetProperty("id").GetString()!);
    }

    private async Task CommentOnLineAsync(string pullApi, CancellationToken cancellationToken)
    {
        var refs = (await GetAsync(pullApi, cancellationToken)).GetProperty("diff_refs");
        var discussion = await PostAsync(
            $"{pullApi}/discussions",
            new
            {
                body = Scenario.PullComment,
                position = new
                {
                    position_type = "text",
                    base_sha = refs.GetProperty("base_sha").GetString(),
                    start_sha = refs.GetProperty("start_sha").GetString(),
                    head_sha = refs.GetProperty("head_sha").GetString(),
                    old_path = Scenario.FileName,
                    new_path = Scenario.FileName,
                    new_line = Scenario.CommentedLine,
                },
            },
            cancellationToken);
        await SendAsync(
            HttpMethod.Put, $"{pullApi}/discussions/{discussion.GetProperty("id").GetString()}", new { resolved = true }, cancellationToken);
    }

    /// <summary>Creates a task below an item, which only GraphQL can do.</summary>
    private async Task<string> CreateChildAsync(string path, long parentId, CancellationToken cancellationToken)
    {
        var types = await QueryAsync(
            "query($path: ID!) { namespace(fullPath: $path) { workItemTypes { nodes { id name } } } }", new { path }, cancellationToken);
        var task = types.GetProperty("namespace").GetProperty("workItemTypes").GetProperty("nodes").EnumerateArray()
            .Single(type => type.GetProperty("name").GetString() == "Task").GetProperty("id").GetString();

        var data = await QueryAsync(
            """
            mutation($path: ID!, $type: WorkItemsTypeID!, $parent: WorkItemID!) {
              workItemCreate(input: { namespacePath: $path, title: "Child", workItemTypeId: $type, hierarchyWidget: { parentId: $parent } }) {
                errors workItem { iid }
              }
            }
            """,
            new { path, type = task, parent = $"gid://gitlab/WorkItem/{parentId}" },
            cancellationToken);
        return data.GetProperty("workItemCreate").GetProperty("workItem").GetProperty("iid").GetString()!;
    }

    private async Task<JsonElement> QueryAsync(string query, object variables, CancellationToken cancellationToken)
    {
        var response = await PostAsync("api/graphql", new { query, variables }, cancellationToken);
        return response.TryGetProperty("errors", out var errors)
            ? throw new InvalidOperationException($"GitLab rejected a query: {errors}")
            : response.GetProperty("data");
    }
}
