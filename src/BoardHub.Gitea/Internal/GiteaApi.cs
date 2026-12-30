using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Text.Json;

namespace BoardHub.Gitea.Internal;

/// <summary>What the platforms of Gitea and Forgejo share. This folder is compiled into the packages of both.</summary>
internal static class GiteaApi
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>Creates the client for an instance of Gitea or Forgejo, which have the same API.</summary>
    public static WebApiClient CreateClient(
        Uri baseAddress,
        Func<HttpRequestMessage, TimeProvider, CancellationToken, Task>? authenticateAsync,
        IPlatformRequestCache? cache,
        TimeProvider? timeProvider,
        Func<HttpClient> createClient)
    {
        var clock = timeProvider ?? TimeProvider.System;
        return new WebApiClient(new Uri(baseAddress, "api/v1/"), JsonOptions, PrepareRequestAsync, createClient, clock, cache);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.UserAgent.ParseAdd("BoardHub");
            return authenticateAsync?.Invoke(request, clock, cancellationToken) ?? Task.CompletedTask;
        }
    }

    public static async Task<IWorkspace?> FindWorkspaceAsync(WebApiClient api, string path, CancellationToken cancellationToken)
    {
        var (owner, name) = Parsing.WorkspacePath(path, "owner/repository");
        var repository = await api.FindAsync<RepositoryDto>(
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", cancellationToken).ConfigureAwait(false);
        return repository is null ? null : new GiteaWorkspace(api, repository);
    }
}
