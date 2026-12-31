using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Text.Json;

namespace BoardHub.GitLab;

/// <summary>
/// Reads issues, epics and merge requests from gitlab.com or a self-managed instance. Workspaces are projects:
/// "group/project", with any number of subgroups in between.
/// </summary>
public sealed class GitLabPlatform : IPlatform
{
    private static readonly JsonSerializerOptions RestOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly JsonSerializerOptions GraphQLOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly GitLabClient _client;

    /// <summary>Initializes a new instance of the <see cref="GitLabPlatform"/> class.</summary>
    /// <param name="options">The options; null for the defaults, which give anonymous access to gitlab.com without a cache.</param>
    /// <exception cref="ArgumentException">The base address is not an absolute HTTP address.</exception>
    public GitLabPlatform(GitLabPlatformOptions? options = null)
        : this(options, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GitLabPlatform(GitLabPlatformOptions? options, Func<HttpClient> createClient)
    {
        var authentication = options?.Authentication;
        var timeProvider = options?.TimeProvider ?? TimeProvider.System;
        var root = GitLabAddress.Normalize(options?.BaseAddress, nameof(options));
        _client = new GitLabClient(CreateApi("api/v4/", RestOptions), CreateApi("api/", GraphQLOptions), root);

        WebApiClient CreateApi(string path, JsonSerializerOptions jsonOptions) =>
            new(new Uri(root, path), jsonOptions, PrepareRequestAsync, createClient, timeProvider, authentication is null, options?.Cache);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            authentication?.AuthenticateAsync(request, timeProvider, cancellationToken) ?? Task.CompletedTask;
    }

    /// <inheritdoc/>
    public string Name => "GitLab";

    /// <inheritdoc/>
    public async Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default)
    {
        var projectPath = Parsing.NestedWorkspacePath(path, ["group/project", "group/subgroup/project"]);
        var project = await _client.Rest.FindAsync<ProjectDto>(
            $"projects/{Uri.EscapeDataString(projectPath)}", cancellationToken).ConfigureAwait(false);
        return project is null ? null : new GitLabWorkspace(_client, project);
    }
}
