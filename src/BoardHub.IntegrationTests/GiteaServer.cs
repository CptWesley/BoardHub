using BoardHub.Gitea;
using DotNet.Testcontainers.Builders;
using System.Text;
using System.Text.Json;

namespace BoardHub.IntegrationTests;

/// <summary>Gitea, and the base of <see cref="ForgejoServer"/>, as both have the same API.</summary>
public class GiteaServer : SelfHostedServer
{
    private const string Admin = "boardhub";

    /// <summary>Only exists inside the container, so it is no secret.</summary>
    private const string Password = "boardhub-integration-tests";

    /// <summary>An item that the open item depends on.</summary>
    public string RelatedItem { get; private set; } = string.Empty;

    /// <summary>The first of the two commits of the merged pull request, whose branch is deleted.</summary>
    public string MergedPullFirstCommit { get; private set; } = string.Empty;

    /// <summary>The path of a repository without any commits.</summary>
    public string EmptyWorkspacePath { get; private set; } = string.Empty;

    protected override string Image => "gitea/gitea:29.0.0";

    protected override string Name => "boardhub-gitea";

    protected override int ContainerPort => 3000;

    protected override int ReusePort => 18081;

    protected override string ReadyPath => "/api/healthz";

    public override IPlatform CreatePlatform(string? token, IPlatformRequestCache? cache = null) => new GiteaPlatform(new()
    {
        BaseAddress = BaseAddress,
        Authentication = token is null ? null : new GiteaPatAuthentication(token),
        Cache = cache,
    });

    protected override ContainerBuilder Configure(ContainerBuilder builder) => builder
        .WithEnvironment("GITEA__security__INSTALL_LOCK", "true")
        .WithEnvironment("GITEA__server__ROOT_URL", BaseAddress.AbsoluteUri);

    protected override async Task<Scenario> SeedAsync(CancellationToken cancellationToken)
    {
        // Fails when the container is reused, as the user exists already; creating the tokens fails if it is anything else.
        await Container.ExecAsync(
            Command($"user create --admin --username {Admin} --password {Password} --email {Admin}@example.com --must-change-password=false"),
            cancellationToken);
        Authenticate(await CreateTokenAsync("all", cancellationToken));
        var token = await CreateTokenAsync("read:repository,read:issue", cancellationToken);

        var owner = $"org-{Guid.NewGuid():N}";
        await PostAsync("api/v1/orgs", new { username = owner, visibility = "public" }, cancellationToken);
        await PostAsync($"api/v1/orgs/{owner}/repos", new { name = "empty" }, cancellationToken);
        EmptyWorkspacePath = $"{owner}/empty";
        var repository = await PostAsync(
            $"api/v1/orgs/{owner}/repos",
            new
            {
                name = Scenario.ProjectName,
                description = Scenario.ProjectDescription,
                @private = true,
                auto_init = true,
                default_branch = Scenario.TargetBranch,
            },
            cancellationToken);
        var path = repository.GetProperty("full_name").GetString()!;
        var api = $"api/v1/repos/{path}";

        var label = await PostAsync($"{api}/labels", new { name = Scenario.Label, color = "#ff0000" }, cancellationToken);
        var labels = new[] { label.GetProperty("id").GetInt64() };
        var milestone = await PostAsync($"{api}/milestones", new { title = Scenario.Milestone }, cancellationToken);
        var openItemId = Number(await PostAsync(
            $"{api}/issues",
            new
            {
                title = Scenario.OpenItemTitle,
                body = Scenario.OpenItemDescription,
                labels,
                assignees = new[] { Admin },
                milestone = milestone.GetProperty("id").GetInt64(),
            },
            cancellationToken));
        await PostAsync($"{api}/issues/{openItemId}/comments", new { body = Scenario.ItemComment }, cancellationToken);

        var closedItemId = Number(await PostAsync($"{api}/issues", new { title = Scenario.ClosedItemTitle }, cancellationToken));
        await SendAsync(HttpMethod.Patch, $"{api}/issues/{closedItemId}", new { state = "closed" }, cancellationToken);
        for (var i = 0; i < Scenario.FillerCount; i++)
            await PostAsync($"{api}/issues", new { title = Scenario.FillerTitle }, cancellationToken);

        RelatedItem = Number(await PostAsync($"{api}/issues", new { title = "Related" }, cancellationToken));
        await PostAsync(
            $"{api}/issues/{openItemId}/dependencies",
            new { owner, repo = Scenario.ProjectName, index = int.Parse(RelatedItem) },
            cancellationToken);

        MergedPullFirstCommit = await CommitAsync(
            api, new { new_branch = Scenario.MergedPullBranch }, "typo.txt", "Fix a typo", cancellationToken);
        await CommitAsync(api, new { branch = Scenario.MergedPullBranch }, "typo2.txt", "Fix another typo", cancellationToken);
        var mergedPullId = await CreatePullAsync(api, new { title = Scenario.MergedPullTitle, head = Scenario.MergedPullBranch }, cancellationToken);
        var merged = await WaitForAsync(
            () => TryMergeAsync($"{api}/pulls/{mergedPullId}", cancellationToken), pull => pull.GetProperty("merged").GetBoolean(), cancellationToken);

        var commitHash = await CommitAsync(
            api,
            new { new_branch = Scenario.OpenPullBranch },
            Scenario.FileName,
            $"Cache sessions\n\nCloses #{openItemId}",
            cancellationToken);
        var openPullId = await CreatePullAsync(
            api,
            new { title = $"WIP: {Scenario.OpenPullTitle}", body = $"Closes #{openItemId}", head = Scenario.OpenPullBranch, labels },
            cancellationToken);
        await CommentOnLineAsync(path, openPullId, cancellationToken);

        // Issues are indexed in the background.
        await WaitForAsync(
            () => GetAsync($"{api}/issues?type=issues&q=timeout", cancellationToken),
            issues => issues.GetArrayLength() == 1,
            cancellationToken);

        return new()
        {
            WorkspacePath = path,
            Username = Admin,
            Token = token,
            OpenItem = openItemId,
            ClosedItem = closedItemId,
            OpenPull = openPullId,
            MergedPull = mergedPullId,
            CommitHash = commitHash,
            MergeCommitHash = merged.GetProperty("merge_commit_sha").GetString()!,
        };
    }

    private static string Number(JsonElement item) => item.GetProperty("number").GetInt64().ToString();

    /// <summary>The image of Forgejo has a command with this name too. It refuses to run as root.</summary>
    private static string[] Command(string arguments) => ["su", "git", "-c", $"gitea admin {arguments}"];

    /// <summary>Creates a token with the command line, as the API requires a password for that.</summary>
    private async Task<string> CreateTokenAsync(string scopes, CancellationToken cancellationToken)
    {
        var result = await Container.ExecAsync(
            Command($"user generate-access-token --username {Admin} --token-name {Guid.NewGuid():N} --scopes {scopes} --raw"), cancellationToken);
        return result.ExitCode == 0
            ? result.Stdout.Trim()
            : throw new InvalidOperationException($"Creating a token failed: {result.Stderr}");
    }

    /// <summary>Adds a file to a branch, and returns the hash of the commit.</summary>
    private async Task<string> CommitAsync(string api, object branch, string file, string message, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.SerializeToNode(branch)!;
        body["message"] = message;
        body["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(Scenario.FileContent));
        var result = await PostAsync($"{api}/contents/{file}", body, cancellationToken);
        return result.GetProperty("commit").GetProperty("sha").GetString()!;
    }

    private async Task<string> CreatePullAsync(string api, object fields, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.SerializeToNode(fields)!;
        body["base"] = Scenario.TargetBranch;
        return Number(await PostAsync($"{api}/pulls", body, cancellationToken));
    }

    /// <summary>
    /// Merges a pull request and deletes its branch, unless the server is still checking whether that is possible. It does not
    /// tell so in the pull request, which looks mergeable already.
    /// </summary>
    private async Task<JsonElement> TryMergeAsync(string pullApi, CancellationToken cancellationToken)
    {
        try
        {
            await PostAsync($"{pullApi}/merge", new { Do = "merge", delete_branch_after_merge = true }, cancellationToken);
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("try again later", StringComparison.OrdinalIgnoreCase))
        {
            // The caller repeats this.
        }

        return await GetAsync(pullApi, cancellationToken);
    }

    private async Task CommentOnLineAsync(string path, string pullId, CancellationToken cancellationToken)
    {
        var api = $"api/v1/repos/{path}/pulls/{pullId}/reviews";
        var review = await PostAsync(
            api,
            new
            {
                @event = "COMMENT",
                comments = new[] { new { path = Scenario.FileName, body = Scenario.PullComment, new_position = Scenario.CommentedLine } },
            },
            cancellationToken);
        var comments = await GetAsync($"{api}/{review.GetProperty("id").GetInt64()}/comments", cancellationToken);

        // Forgejo has no API to resolve a thread, only its website can. It keeps the session in a cookie.
        using var website = new HttpClient { BaseAddress = BaseAddress };
        await SubmitAsync("user/login", new() { ["user_name"] = Admin, ["password"] = Password });
        await SubmitAsync(
            $"{path}/issues/resolve_conversation",
            new() { ["origin"] = "timeline", ["action"] = "Resolve", ["comment_id"] = comments[0].GetProperty("id").GetInt64().ToString() });

        async Task SubmitAsync(string page, Dictionary<string, string> form)
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await website.PostAsync(page, content, cancellationToken);
            response.EnsureSuccessStatusCode();
        }
    }
}
