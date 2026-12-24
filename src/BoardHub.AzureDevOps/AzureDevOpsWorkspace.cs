using System.Runtime.CompilerServices;
using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.AzureDevOps;

internal sealed class AzureDevOpsWorkspace(AzureDevOpsOrganization organization, ProjectDto project) : IWorkspace
{
    private const int PullRequestPageSize = 100;

    /// <summary>Descriptions in lists of pull requests are cut off at this length.</summary>
    private const int ListedDescriptionLength = 400;

    public string Path => $"{organization.Name}/{project.Name}";

    public string Name => project.Name;

    public string? Description => project.Description;

    public Uri Url { get; } = organization.WebUrl(project.Name);

    private string ApiPath => $"{organization.UrlPath(project.Name)}/_apis";

    public async IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(
        WorkItemState? state = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var stateFilter = "";
        if (state is not null)
        {
            var types = await organization.GetWorkItemTypesAsync(project.Name, cancellationToken).ConfigureAwait(false);
            var names = types
                .SelectMany(type => type.States)
                .Where(candidate => AzureDevOpsOrganization.ToState(candidate) == state)
                .Select(candidate => $"'{candidate.Name.Replace("'", "''")}'")
                .Distinct()
                .ToList();
            if (names.Count == 0)
                yield break;

            stateFilter = $" AND [System.State] IN ({string.Join(", ", names)})";
        }

        // Queries only return ids and have no paging, so continue below the last id that was seen.
        for (var lastId = int.MaxValue; ;)
        {
            var query = $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.Id] < {lastId}{stateFilter} ORDER BY [System.Id] DESC";
            var result = await organization.Api.PostAsync<QueryResultDto>(
                $"{ApiPath}/wit/wiql?$top={AzureDevOpsOrganization.WorkItemBatchSize}&api-version=7.1",
                new { query },
                cancellationToken).ConfigureAwait(false);
            if (result.WorkItems.Count == 0)
                yield break;

            var ids = result.WorkItems.Select(item => item.Id).ToList();
            foreach (var item in await organization.GetWorkItemsAsync(ids, cancellationToken).ConfigureAwait(false))
            {
                // Two types can use the same state name with a different meaning, so check again per item.
                if (state is null || item.State == state)
                    yield return item;
            }

            if (ids.Count < AzureDevOpsOrganization.WorkItemBatchSize)
                yield break;

            lastId = ids[ids.Count - 1];
        }
    }

    public async Task<IWorkItem?> GetWorkItemAsync(string id, CancellationToken cancellationToken = default)
    {
        var item = await organization.Api.FindAsync<WorkItemDto>(
            $"{ApiPath}/wit/workitems/{Parsing.ItemNumber(id)}?$expand=relations&api-version=7.1", cancellationToken).ConfigureAwait(false);
        return item is null ? null : await organization.CreateWorkItemAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        PullRequestState? state = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var status = state switch
        {
            PullRequestState.Open => "active",
            PullRequestState.Merged => "completed",
            PullRequestState.Closed => "abandoned",
            _ => "all",
        };

        for (var skip = 0; ; skip += PullRequestPageSize)
        {
            var page = await organization.Api.GetAsync<ListDto<PullRequestDto>>(
                $"{ApiPath}/git/pullrequests?searchCriteria.status={status}&$top={PullRequestPageSize}&$skip={skip}&api-version=7.1",
                cancellationToken).ConfigureAwait(false);

            foreach (var listed in page.Value)
            {
                var pull = listed.Description?.Length >= ListedDescriptionLength
                    ? await FindPullRequestAsync(listed.PullRequestId, cancellationToken).ConfigureAwait(false) ?? listed
                    : listed;
                yield return new AzureDevOpsPullRequest(organization, project, pull);
            }

            if (page.Value.Count < PullRequestPageSize)
                yield break;
        }
    }

    public async Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default)
    {
        var pull = await FindPullRequestAsync(Parsing.ItemNumber(id), cancellationToken).ConfigureAwait(false);
        return pull is null ? null : new AzureDevOpsPullRequest(organization, project, pull);
    }

    private Task<PullRequestDto?> FindPullRequestAsync(int id, CancellationToken cancellationToken) =>
        organization.Api.FindAsync<PullRequestDto>($"{ApiPath}/git/pullrequests/{id}?api-version=7.1", cancellationToken);
}
