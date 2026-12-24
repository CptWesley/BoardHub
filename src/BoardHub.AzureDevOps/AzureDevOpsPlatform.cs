using System.Text.Json;
using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.AzureDevOps;

/// <summary>Reads work items and pull requests from dev.azure.com. Workspaces are projects: "organization/project".</summary>
public sealed class AzureDevOpsPlatform : IPlatform
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly WebApiClient _api;

    public AzureDevOpsPlatform(IAzureDevOpsAuthentication authentication)
        : this(authentication, SharedHttpClientFactory.CreateClient)
    {
    }

    internal AzureDevOpsPlatform(IAzureDevOpsAuthentication authentication, Func<HttpClient> createClient)
    {
        if (authentication is null)
            throw new ArgumentNullException(nameof(authentication));

        _api = new WebApiClient(new Uri("https://dev.azure.com/"), JsonOptions, authentication.AuthenticateAsync, createClient);
    }

    public string Name => "Azure DevOps";

    public async Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default)
    {
        var (organization, name) = Parsing.WorkspacePath(path, "organization/project");
        var project = await _api.FindAsync<ProjectDto>(
            $"{Uri.EscapeDataString(organization)}/_apis/projects/{Uri.EscapeDataString(name)}?api-version=7.1",
            cancellationToken).ConfigureAwait(false);
        return project is null ? null : new AzureDevOpsWorkspace(new AzureDevOpsOrganization(_api, organization), project);
    }
}
