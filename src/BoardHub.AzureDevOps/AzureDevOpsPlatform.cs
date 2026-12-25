using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Text.Json;

namespace BoardHub.AzureDevOps;

/// <summary>
/// Reads work items and pull requests from dev.azure.com. Workspaces are projects, "organization/project", or a single
/// repository in one, "organization/project/repository".
/// </summary>
public sealed class AzureDevOpsPlatform : IPlatform
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly WebApiClient _api;

    /// <summary>Initializes a new instance of the <see cref="AzureDevOpsPlatform"/> class.</summary>
    /// <param name="options">The options; null for the defaults, which give anonymous access without a cache.</param>
    public AzureDevOpsPlatform(AzureDevOpsPlatformOptions? options = null)
        : this(options, SharedHttpClientFactory.CreateClient)
    {
    }

    internal AzureDevOpsPlatform(AzureDevOpsPlatformOptions? options, Func<HttpClient> createClient)
    {
        var authentication = options?.Authentication;
        var timeProvider = options?.TimeProvider ?? TimeProvider.System;
        _api = new WebApiClient(
            new Uri("https://dev.azure.com/"), JsonOptions, PrepareRequestAsync, createClient, timeProvider, options?.Cache);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            authentication?.AuthenticateAsync(request, timeProvider, cancellationToken) ?? Task.CompletedTask;
    }

    /// <inheritdoc/>
    public string Name => "Azure DevOps";

    /// <inheritdoc/>
    public async Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default)
    {
        var parts = Parsing.WorkspacePath(path, ["organization/project", "organization/project/repository"]);
        var organization = new AzureDevOpsOrganization(_api, parts[0]);
        if (parts.Length == 3)
        {
            var repository = await _api.FindAsync<RepositoryDto>(
                $"{organization.UrlPath(parts[1])}/_apis/git/repositories/{Uri.EscapeDataString(parts[2])}?api-version=7.1",
                cancellationToken).ConfigureAwait(false);
            return repository is null ? null : new AzureDevOpsWorkspace(organization, repository.Project, repository);
        }

        var project = await _api.FindAsync<ProjectDto>(
            $"{organization.UrlPath()}/_apis/projects/{Uri.EscapeDataString(parts[1])}?api-version=7.1",
            cancellationToken).ConfigureAwait(false);
        return project is null ? null : new AzureDevOpsWorkspace(organization, project);
    }
}
