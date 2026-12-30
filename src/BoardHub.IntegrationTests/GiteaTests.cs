namespace BoardHub.IntegrationTests;

public sealed class GiteaTests(GiteaServer server) : GiteaTests<GiteaServer>(server);

public sealed class ForgejoTests(ForgejoServer server) : GiteaTests<ForgejoServer>(server);

/// <summary>What only Gitea and Forgejo have.</summary>
/// <typeparam name="TServer">The server, which all tests of a class share.</typeparam>
public abstract class GiteaTests<TServer>(TServer server) : SelfHostedTests<TServer>(server)
    where TServer : GiteaServer
{
    [Fact]
    public async Task RelatedWorkItems_AreReadFromBothSides()
    {
        var item = await GetWorkItemAsync(Scenario.OpenItem);

        var related = Assert.Single(await item.GetRelatedWorkItemsAsync(Token).ToListAsync(Token));

        Assert.Equal(Server.RelatedItem, related.Id);
        Assert.Equal(Scenario.WorkspacePath, related.WorkspacePath);
        Assert.Equal([Scenario.OpenItem], await related.GetRelatedWorkItemsAsync(Token).Select(found => found.Id).ToListAsync(Token));
    }

    [Fact]
    public async Task MergedPullRequest_IsFoundByEveryCommit()
    {
        var workspace = await GetWorkspaceAsync();

        foreach (var hash in new[] { Server.MergedPullFirstCommit, Scenario.MergeCommitHash, Server.MergedPullFirstCommit[..10] })
        {
            var pulls = await workspace.GetPullRequestsByCommitAsync(hash, Token).ToListAsync(Token);
            Assert.Equal([Scenario.MergedPull], pulls.Select(pull => pull.Id));
        }
    }

    [Fact]
    public async Task DeletedSourceBranch_KeepsItsName()
    {
        var workspace = await GetWorkspaceAsync();

        var pulls = await workspace.GetPullRequestsBySourceBranchAsync(Scenario.MergedPullBranch, cancellationToken: Token).ToListAsync(Token);

        Assert.Equal(Scenario.MergedPullBranch, Assert.Single(pulls).SourceBranch);
    }

    [Fact]
    public async Task EmptyWorkspace_HasNothing()
    {
        // The repository is public, so this also covers anonymous access.
        var workspace = Found(await Server.CreatePlatform(token: null).GetWorkspaceAsync(Server.EmptyWorkspacePath, Token));

        Assert.Null(workspace.Description);
        Assert.Empty(await workspace.GetWorkItemsAsync(cancellationToken: Token).ToListAsync(Token));
        Assert.Empty(await workspace.GetPullRequestsAsync(cancellationToken: Token).ToListAsync(Token));
        Assert.Empty(await workspace.GetPullRequestsByCommitAsync(new string('0', 40), Token).ToListAsync(Token));
    }
}
