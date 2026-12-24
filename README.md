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

## Interactive sign-in

Instead of supplying a personal access token, users can sign in with a browser, on this or any other device:

```csharp
Task ShowCode(DeviceCodePrompt prompt, CancellationToken cancellationToken)
{
    Console.WriteLine($"Open {prompt.VerificationUri} and enter {prompt.UserCode}");
    return Task.CompletedTask;
}

IPlatform gitHub = new GitHubPlatform(new GitHubDeviceFlowAuthentication(clientId, ShowCode));
IPlatform azureDevOps = new AzureDevOpsPlatform(new AzureDevOpsDeviceFlowAuthentication(clientId, ShowCode, tenant));
```

For Azure DevOps, an app that runs on the user's own device can skip the code and open the default browser instead,
through [MSAL](https://learn.microsoft.com/entra/msal/dotnet/):

```csharp
IPlatform azureDevOps = new AzureDevOpsPlatform(new AzureDevOpsInteractiveAuthentication(clientId, tenant));
```

A browser that is closed halfway goes unnoticed, so pass a cancellation token to stop waiting.

The first request shows the code or opens the browser, and waits until the user has signed in. Tokens are renewed
automatically where the vendor supports it; once that is no longer possible, the next request asks the user again. Tokens
are only kept in memory, so users sign in again after a restart.

The client ID comes from an app you register once with the vendor. No client secret is needed.

- **GitHub**: a GitHub App (recommended) or OAuth app, with *Enable Device Flow* checked. Give a GitHub App read-only access
  to Issues and Pull requests, and install it on the repositories to read. An OAuth app requests the `repo` scope by
  default, which includes write access, as GitHub has no read-only scope for private repositories.
- **Azure DevOps**: a Microsoft Entra app registration with the delegated Azure DevOps permissions `vso.work` and
  `vso.code`. The device flow needs *Allow public client flows* enabled; the browser needs the redirect URI
  `http://localhost` under *Mobile and desktop applications*. Without a tenant, any work or school account can sign in,
  which requires a multitenant registration. Personal Microsoft accounts are not supported.
