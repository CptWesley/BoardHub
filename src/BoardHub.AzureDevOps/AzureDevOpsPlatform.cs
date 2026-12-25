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
        var (organization, name) = Parsing.WorkspacePath(path, "organization/project");
        var project = await _api.FindAsync<ProjectDto>(
            $"{Uri.EscapeDataString(organization)}/_apis/projects/{Uri.EscapeDataString(name)}?api-version=7.1",
            cancellationToken).ConfigureAwait(false);
        return project is null ? null : new AzureDevOpsWorkspace(new AzureDevOpsOrganization(_api, organization), project);
    }
}
