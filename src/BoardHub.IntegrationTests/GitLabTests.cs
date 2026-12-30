namespace BoardHub.IntegrationTests;

public sealed class GitLabTests(GitLabServer server) : SelfHostedTests<GitLabServer>(server)
{
    [Fact]
    public async Task Hierarchy_IsRead()
    {
        var parent = await GetWorkItemAsync(Scenario.OpenItem);

        var child = Assert.Single(await parent.GetChildrenAsync(Token).ToListAsync(Token));

        Assert.Equal(Server.ChildItem, child.Id);
        Assert.Equal(WorkItemKind.Task, child.Kind);
        Assert.Equal(Scenario.OpenItem, Found(await child.GetParentAsync(Token)).Id);
        Assert.Null(await parent.GetParentAsync(Token));
    }

    [Fact]
    public async Task RelatedWorkItems_AreRead()
    {
        var item = await GetWorkItemAsync(Scenario.OpenItem);

        var related = await item.GetRelatedWorkItemsAsync(Token).ToListAsync(Token);

        Assert.Equal([Server.RelatedItem], related.Select(found => found.Id));
    }
}
