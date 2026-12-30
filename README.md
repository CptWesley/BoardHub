# BoardHub
Abstraction APIs over various git providers boards/tickets/issues.

## Installation

```sh
dotnet add package BoardHub
```

The package supports every platform. The shared interfaces are in the namespace `BoardHub.Core`, and those of each platform in
`BoardHub.GitHub`, `BoardHub.GitLab`, `BoardHub.Gitea`, `BoardHub.Forgejo` and `BoardHub.AzureDevOps`.

## Usage

Everything after the constructor is vendor-agnostic and read-only:

```csharp
IPlatform platform = new GitHubPlatform(new() { Authentication = new GitHubPatAuthentication(token) });
// or: new GitLabPlatform(new() { Authentication = new GitLabPatAuthentication(token) });
// or: new GiteaPlatform(new() { Authentication = new GiteaPatAuthentication(token) });
// or: new ForgejoPlatform(new() { Authentication = new ForgejoPatAuthentication(token) });
// or: new AzureDevOpsPlatform(new() { Authentication = new AzureDevOpsPatAuthentication(token) });

// "owner/repository" for GitHub, Gitea and Forgejo, "group/project" or "group/subgroup/project" for GitLab,
// "organization/project" or "organization/project/repository" for Azure DevOps
var workspace = await platform.GetWorkspaceAsync("owner/repository");

await foreach (var item in workspace!.GetWorkItemsAsync(WorkItemState.Open))
{
    var parent = await item.GetParentAsync();
    var children = await item.GetChildrenAsync().ToListAsync();
    var related = await item.GetRelatedWorkItemsAsync().ToListAsync();
    var pullRequests = await item.GetPullRequestsAsync().ToListAsync();
    var discussions = await item.GetDiscussionsAsync().ToListAsync();
}

// From a commit to its pull requests, and from those to the issues, tickets or tasks behind them
await foreach (var pullRequest in workspace.GetPullRequestsByCommitAsync("<full commit hash>"))
{
    await foreach (var workItem in pullRequest.GetWorkItemsAsync())
        Console.WriteLine($"{pullRequest.Title}: {workItem.Title}");
}

// The work items a commit links to itself, which also works for commits without a pull request
var linked = await workspace.GetWorkItemsByCommitAsync("<full commit hash>").ToListAsync();

// The pull requests of a branch, and the work items about a subject
var current = await workspace.GetPullRequestsBySourceBranchAsync("feature/login", PullRequestState.Open).ToListAsync();
var found = await workspace.SearchWorkItemsAsync("login timeout").ToListAsync();
```

Everything that returns several items is an `IAsyncEnumerable<T>`. Requests are only sent while enumerating, and again for every
enumeration, so use `ToListAsync` to go over the results more than once. That method is part of .NET 10 and later; for older
versions, it is in the `System.Linq.AsyncEnumerable` package.

Without the `Authentication` option, as in `new GitHubPlatform()`, access is anonymous: only public repositories and
projects can be read, and GitHub applies a much lower rate limit. GitHub also refuses to tell which issues and pull
requests are linked to each other without authentication.

On GitHub, the work items of a pull request are the issues that merging it closes: those linked manually or with a keyword
such as `Fixes #1`. Issues that are only mentioned are not included. Likewise, the pull
requests of an issue are those that close it, not every one that mentions it.

On GitLab, a workspace is a project, with any number of subgroups in its path. Its work items are issues, tasks, incidents and
every other type that belongs to the project. Epics belong to a group instead, so they are not listed, but they are returned as
parents, children and related items; their `WorkspacePath` is that of the group, which can't be opened as a workspace. The work
items of a merge request are the issues that merging it closes, and those of a commit are the issues its message closes
according to the default closing pattern of GitLab, such as `Closes #1, #2 and group/project#3`. The custom statuses and
iterations of paid tiers are not available: `StateName` is `open` or `closed`, and `Iteration` is the milestone.

On Gitea and Forgejo, the work items of a pull request are the issues that merging it closes: those that its title, description
or comments refer to with a keyword, such as `Fixes #1`, assuming that the instance uses the default keywords. Issues have no
types and no hierarchy, so their `Kind` is always `Issue`, and they never have a parent or children. Neither vendor can tell
which pull requests contain a commit, so finding those takes a request for most pull requests of the repository. They are
returned as soon as they are found, newest first, so stop enumerating when one is enough.

On Azure DevOps, a workspace is a project or one of its repositories. Work items belong to the project, so the workspace of a
repository has all work items of the project, but only the pull requests of the repository. Use it when the repository is
known: finding the pull requests of a commit then takes a single request, instead of one for every repository in the project.
The `WorkspacePath` of an item is always that of the project.

The work items of a commit are those linked to the commit itself. On GitHub, Gitea and Forgejo, those are the issues its
message closes with a keyword; on Azure DevOps, the work items with a link to the commit. Work items that are only linked to a
pull request with the commit are not included.

Azure DevOps has separate fields for the reproduction steps and acceptance criteria of a work item, which other vendors keep in
the description. The `Description` therefore includes them, each below a heading.

Searching finds the work items that contain every word in their title or description, in any order. GitHub also searches
comments, returns the best matches first and stops after 1000 results. GitLab returns the newest items first and only finds
whole words. Azure DevOps returns the newest items first, and only finds parts of words in titles. Gitea and Forgejo return the
newest items first; whether they find parts of words depends on the version and the search engine of the instance.

GitHub finds the pull requests of a branch only if the branch is in the repository itself or in a fork with the same owner.
Gitea only finds those of branches in the repository itself, while Forgejo includes all forks.

Related work items are those linked outside the hierarchy. On Azure DevOps, that is every other type of link between work
items, custom ones included, but not links to other organizations. On GitHub, it is the issues that block an issue or are
blocked by it; duplicates and mentions are not included. On Gitea and Forgejo, it is the issues that an issue depends on or
that depend on it. On GitLab, it is the linked items, whether they are related, blocking or blocked.

Platforms are thread-safe and don't need to be disposed. They share one connection pool, whose connections are replaced
periodically so that DNS changes are picked up.

| BoardHub       | GitHub                                       | GitLab                                | Gitea and Forgejo                        | Azure DevOps                    |
|----------------|----------------------------------------------|---------------------------------------|------------------------------------------|---------------------------------|
| `IWorkspace`   | Repository                                   | Project                               | Repository                               | Project or repository           |
| `IWorkItem`    | Issue                                        | Work item: issue, task, epic, etc.    | Issue                                    | Work item                       |
| Hierarchy      | Sub-issues                                   | Parent and child items                | Not available                            | Parent and child links          |
| `Kind`         | Issue type                                   | Work item type                        | Always an issue                          | Work item type                  |
| `StateReason`  | Why an issue was closed or reopened          | Not available                         | Not available                            | Reason                          |
| `Iteration`    | Milestone                                    | Milestone                             | Milestone                                | Iteration path                  |
| `Areas`        | Not available                                | Not available                         | Not available                            | Area path                       |
| `Priority`     | Not available                                | Not available                         | Not available                            | Priority                        |
| `IPullRequest` | Pull request                                 | Merge request                         | Pull request                             | Pull request                    |
| Linked items   | Issues closed by the pull request            | Issues closed by the merge request    | Issues closed by the pull request        | Linked work items               |
| Related items  | Issue dependencies                           | Linked items                          | Issue dependencies                       | All other work item links       |
| `IDiscussion`  | Comment, review summary or review thread     | Comment or thread, not system notes   | Comment, review summary or review thread | Comment or pull request thread  |

## GitHub Enterprise Server

To read from a GitHub Enterprise Server instead of github.com, set its address. GitHub Enterprise Server 3.19 or later is
required.

```csharp
IPlatform platform = new GitHubPlatform(new()
{
    BaseAddress = new Uri("https://github.example.com"),
    Authentication = new GitHubPatAuthentication(token),
});
```

Use the address of the website, not that of the API. Parents and children of issues come from the GraphQL API on a server, so
unlike on github.com, they require authentication. GitHub Enterprise Cloud with data residency, on ghe.com, is not supported.

## Self-managed GitLab

To read from another instance than gitlab.com, set its address. GitLab 18.9 or later is required, in any edition.

```csharp
IPlatform platform = new GitLabPlatform(new()
{
    BaseAddress = new Uri("https://gitlab.example.com"),
    Authentication = new GitLabPatAuthentication(token),
});
```

Personal, group and project access tokens all work, and need the `read_api` scope.

## Gitea and Forgejo

Each has its own platform: `GiteaPlatform` in `BoardHub.Gitea` reads from gitea.com by default, and `ForgejoPlatform` in
`BoardHub.Forgejo` from codeberg.org. To read from another instance, set its address. Gitea 1.22 or Forgejo 9 or later is
required.

```csharp
IPlatform platform = new ForgejoPlatform(new()
{
    BaseAddress = new Uri("https://git.example.com"),
    Authentication = new ForgejoPatAuthentication(token),
});
```

Access tokens need the scopes `read:repository` and `read:issue`.

## Azure DevOps Server

To read from an Azure DevOps Server instead of dev.azure.com, set its address, without the collection. Azure DevOps Server
2022.1 or later is required.

```csharp
IPlatform platform = new AzureDevOpsPlatform(new()
{
    BaseAddress = new Uri("https://devops.example.com/tfs"),
    Authentication = new AzureDevOpsPatAuthentication(token),
});

// The collection takes the place of the organization
var workspace = await platform.GetWorkspaceAsync("DefaultCollection/project");
```

Leave out `/tfs` if the addresses of the server don't have it. Use a personal access token with the scopes Work Items (Read) and
Code (Read); interactive sign-in only works for dev.azure.com. The server refuses these tokens while IIS Basic Authentication is
enabled. Searching requires a SQL Server with full-text search, which SQL Server Express may lack.

## Caching

By default, every request is sent to the vendor. To reuse responses, set the `Cache` option. `PlatformRequestCache` keeps them
in memory:

```csharp
IPlatform platform = new GitHubPlatform(new()
{
    Authentication = new GitHubPatAuthentication(token),
    Cache = new PlatformRequestCache(new()
    {
        MaxRequests = 1000,
        MaxAge = TimeSpan.FromMinutes(5),
        MaxBytes = 50_000_000,
    }),
});
```

All limits are optional and can be combined; without any, everything is kept forever. The responses that were stored first are
removed first, no matter how often they are used. `MaxBytes` applies to the keys and responses together, at two bytes per
character. A response that exceeds it by itself is not stored.

To use any other storage, implement `IPlatformRequestCache`. For example, with `IMemoryCache` from the
`Microsoft.Extensions.Caching.Memory` package:

```csharp
class MemoryRequestCache(IMemoryCache cache) : IPlatformRequestCache
{
    public Task<string?> GetAsync(string key, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        Task.FromResult(cache.Get<string>(key));

    public Task SetAsync(string key, string response, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        cache.Set(key, response, TimeSpan.FromMinutes(5));
        return Task.CompletedTask;
    }
}
```

The cache decides how long responses are kept, and thus how outdated the results can be. Only successful responses are
stored, so failures and items that don't exist are requested again. Requests for signing in never go through the cache.

Keys contain the host, so one cache can serve several vendors, but they do not tell users apart. **Use a separate cache or key
prefix per user**, or users can get to see what only others have access to.

## Interactive sign-in

Instead of supplying a personal access token, users can sign in with a browser, on this or any other device:

```csharp
Task ShowCode(DeviceCodePrompt prompt, CancellationToken cancellationToken)
{
    Console.WriteLine($"Open {prompt.VerificationUri} and enter {prompt.UserCode}");
    return Task.CompletedTask;
}

IPlatform gitHub = new GitHubPlatform(new()
{
    Authentication = new GitHubDeviceFlowAuthentication(clientId, ShowCode),
});
IPlatform gitLab = new GitLabPlatform(new()
{
    Authentication = new GitLabDeviceFlowAuthentication(clientId, ShowCode),
});
IPlatform gitea = new GiteaPlatform(new()
{
    Authentication = new GiteaDeviceFlowAuthentication(clientId, ShowCode),
});
IPlatform azureDevOps = new AzureDevOpsPlatform(new()
{
    Authentication = new AzureDevOpsDeviceFlowAuthentication(clientId, ShowCode, tenant),
});
```

The first request shows the code and waits until the user has signed in. Tokens are renewed automatically where the
vendor supports it; once that is no longer possible, the next request shows a new code. Tokens are only kept in memory, so
users sign in again after a restart.

Set the `TimeProvider` option of the platform to replace the system clock that decides when tokens are renewed and how long to
wait between checks whether the user is done, for example in tests. Caches and custom authentication get the same clock with
every request.

The client ID comes from an app you register once with the vendor. No client secret is needed.

- **GitHub**: a GitHub App (recommended) or OAuth app, with *Enable Device Flow* checked. Give a GitHub App read-only access
  to Issues and Pull requests, and install it on the repositories to read. An OAuth app requests the `repo` scope by
  default, which includes write access, as GitHub has no read-only scope for private repositories. For a GitHub Enterprise
  Server, register the app on the server, and pass its address to `GitHubDeviceFlowAuthentication` as well as to the platform.
- **GitLab**: an OAuth application of a user, group or instance with the `read_api` scope, and with *Confidential* unchecked.
  For a self-managed instance, pass its address to `GitLabDeviceFlowAuthentication` as well as to the platform.
- **Gitea**: an OAuth2 application of a user, organization or instance, with *Confidential Client* unchecked and the device flow
  enabled. Requires Gitea 29 or later. For another instance than gitea.com, pass its address to `GiteaDeviceFlowAuthentication` as
  well as to the platform. Forgejo does not support this.
- **Azure DevOps**: a Microsoft Entra app registration with *Allow public client flows* enabled and the delegated Azure
  DevOps permissions `vso.work` and `vso.code`. Without a tenant, any work or school account can sign in, which requires a
  multitenant registration. Personal Microsoft accounts and Azure DevOps Server are not supported.
