namespace BoardHub.IntegrationTests;

public sealed class GitLabTests(GitLabServer server) : SelfHostedTests<GitLabServer>(server)
{
    [Fact]
    public async Task Hierarchy_IsRead()
    {
        var parent = await GetWorkItemAsync(Scenario.OpenItem);

        var child = Assert.Single(await parent.GetLinkedWorkItemsAsync(WorkItemRelationships.Child, Token).ToListAsync(Token)).WorkItem;

        Assert.Equal(Server.ChildItem, child.Id);
        Assert.Equal(WorkItemKind.Task, child.Kind);
        Assert.Equal([$"{Scenario.OpenItem}: Parent"], await DescribeAsync(child.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token)));
        Assert.Empty(await DescribeAsync(parent.GetLinkedWorkItemsAsync(WorkItemRelationships.Parent, Token)));
    }

    [Fact]
    public async Task RelatedWorkItems_AreRead()
    {
        var item = await GetWorkItemAsync(Scenario.OpenItem);

        Assert.Equal(
            [$"{Scenario.RelatedItem}: Related"], await DescribeAsync(item.GetLinkedWorkItemsAsync(WorkItemRelationships.Related, Token)));
    }

    [Fact]
    public async Task DuplicatesAndClones_AreRead()
    {
        const WorkItemRelationships filter = WorkItemRelationships.Duplicate | WorkItemRelationships.Original
            | WorkItemRelationships.CloneSource | WorkItemRelationships.CloneTarget;
        var workspace = Found(await Server.CreatePlatform(Scenario.Token).GetWorkspaceAsync(Server.OtherWorkspacePath, Token));

        var links = new List<string>();
        foreach (var id in new[] { "1", "2", "3" })
        {
            var item = Found(await workspace.GetWorkItemAsync(id, Token));
            links.Add(string.Join(", ", await DescribeAsync(item.GetLinkedWorkItemsAsync(filter, Token))));
        }

        Assert.Equal(["2: Duplicate, 3: CloneTarget", "1: Original", "1: CloneSource"], links);
    }
}
