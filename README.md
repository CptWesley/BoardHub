# BoardHub
Abstraction APIs over various git providers boards/tickets/issues.

## Usage

Everything after the constructor is vendor-agnostic and read-only:

```csharp
IPlatform platform = new GitHubPlatform(new GitHubPatAuthentication(token));
// or: new AzureDevOpsPlatform(new AzureDevOpsPatAuthentication(token));

// "owner/repository" for GitHub, "organization/project" for Azure DevOps
var workspace = await platform.GetWorkspaceAsync("owner/repository");

await foreach (var item in workspace!.GetWorkItemsAsync(WorkItemState.Open))
{
    var parent = await item.GetParentAsync();
    var children = await item.GetChildrenAsync();
    var discussions = await item.GetDiscussionsAsync();
}
```

Without an authentication argument, as in `new GitHubPlatform()`, access is anonymous: only public repositories and
projects can be read, and GitHub applies a much lower rate limit.

Platforms are thread-safe and don't need to be disposed. They share one connection pool, whose connections are replaced
periodically so that DNS changes are picked up.

| BoardHub       | GitHub                                       | Azure DevOps                    |
|----------------|----------------------------------------------|---------------------------------|
| `IWorkspace`   | Repository                                   | Project                         |
| `IWorkItem`    | Issue                                        | Work item                       |
| Hierarchy      | Sub-issues                                   | Parent and child links          |
| `Kind`         | Issue type                                   | Work item type                  |
| `IPullRequest` | Pull request                                 | Pull request                    |
| `IDiscussion`  | Comment, review summary or review thread     | Comment or pull request thread  |
