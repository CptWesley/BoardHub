using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Text.Json;

namespace BoardHub.AzureDevOps;

/// <summary>Reads work items and pull requests from dev.azure.com. Workspaces are projects: "organization/project".</summary>
public sealed class AzureDevOpsPlatform : IPlatform
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly WebApiClient _api;

    /// <summary>Initializes a new instance of the <see cref="AzureDevOpsPlatform"/> class.</summary>
    /// <param name="authentication">Authenticates the requests; null for anonymous access, which only reaches public projects.</param>
    public AzureDevOpsPlatform(IAzureDevOpsAuthentication? authentication = null)
        : this(authentication, SharedHttpClientFactory.CreateClient)
    {
    }

    internal AzureDevOpsPlatform(IAzureDevOpsAuthentication? authentication, Func<HttpClient> createClient)
    {
        _api = new WebApiClient(new Uri("https://dev.azure.com/"), JsonOptions, PrepareRequestAsync, createClient);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            authentication?.AuthenticateAsync(request, cancellationToken) ?? Task.CompletedTask;
    }

    /// <inheritdoc/>
    public string Name => "Azure DevOps";

    /// <inheritdoc/>
    public async Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default)
    {
        var (organization, name) = Parsing.WorkspacePath(path, "organization/project");
        var project = await _api.FindAsync<ProjectDto>(
            $"{Uri.EscapeDataString(organization)}/_apis/projects/{Uri.EscapeDataString(name)}?api-version=7.1",
            cancellationToken).ConfigureAwait(false);
        return project is null ? null : new AzureDevOpsWorkspace(new AzureDevOpsOrganization(_api, organization), project);
    }
}
