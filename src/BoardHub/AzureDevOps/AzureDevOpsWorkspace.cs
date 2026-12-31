using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Runtime.CompilerServices;

namespace BoardHub.AzureDevOps;

/// <summary>
/// A project, or one of its repositories. Work items belong to projects, so a repository only narrows down the pull requests.
/// </summary>
internal sealed class AzureDevOpsWorkspace(
    AzureDevOpsOrganization organization, ProjectDto project, RepositoryDto? repository = null) : IWorkspace
{
    private const int PullRequestPageSize = 100;

    /// <summary>How many repositories to search for a commit at the same time.</summary>
    private const int MaxConcurrentQueries = 10;

    /// <summary>
    /// How many work items of a query to load first. Loading takes about 0.1 seconds per item, which is wasted when only the first
    /// few are used, so batches start small and double in size from there.
    /// </summary>
    private const int FirstWorkItemBatchSize = 10;

    /// <summary>The most artifacts Azure DevOps looks up links to per request.</summary>
    private const int ArtifactBatchSize = 200;

    /// <summary>Descriptions in lists of pull requests are cut off at this length.</summary>
    private const int ListedDescriptionLength = 400;

    public string Path => repository is null
        ? $"{organization.Name}/{project.Name}"
        : $"{organization.Name}/{project.Name}/{repository.Name}";

    public string Name => repository?.Name ?? project.Name;

    // Repositories don't have a description.
    public string? Description => repository is null ? project.Description : null;

    public Uri Url { get; } = organization.WebUrl(
        project.Name, repository is null ? string.Empty : $"/_git/{Uri.EscapeDataString(repository.Name)}");

    private string ApiPath => $"{organization.UrlPath(project.Name)}/_apis";

    public IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(
        WorkItemState? state = null, CancellationToken cancellationToken = default) =>
        QueryWorkItemsAsync(string.Empty, state, cancellationToken);

    // Not an iterator itself, so that an invalid text is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> SearchWorkItemsAsync(
        string text, WorkItemState? state = null, CancellationToken cancellationToken = default) =>
        QueryWorkItemsAsync(string.Concat(Parsing.SearchWords(text).Select(ContainsWord)), state, cancellationToken);

    /// <summary>The condition that a word occurs in a work item. Long texts can only be searched for whole words.</summary>
    private static string ContainsWord(string word)
    {
        var literal = $"'{word.Replace("'", "''")}'";
        return $" AND ([System.Title] CONTAINS {literal}"
            + $" OR [System.Description] CONTAINS WORDS {literal}"
            + $" OR [{WorkItemFields.AcceptanceCriteriaName}] CONTAINS WORDS {literal}"
            + $" OR [{WorkItemFields.ReproductionStepsName}] CONTAINS WORDS {literal})";
    }

    /// <summary>Streams the work items of the project that match extra conditions, which each start with "AND".</summary>
    private async IAsyncEnumerable<IWorkItem> QueryWorkItemsAsync(
        string conditions,
        WorkItemState? state,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stateFilter = string.Empty;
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

        var batchSize = FirstWorkItemBatchSize;
        await foreach (var ids in QueryWorkItemIdsAsync(stateFilter + conditions, cancellationToken).ConfigureAwait(false))
        {
            for (var offset = 0; offset < ids.Count;)
            {
                var batch = ids.Skip(offset).Take(batchSize).ToList();
                await foreach (var item in organization.GetWorkItemsAsync(batch, project.Name, cancellationToken).ConfigureAwait(false))
                {
                    // Two types can use the same state name with a different meaning, so check again per item.
                    if (state is null || item.State == state)
                        yield return item;
                }

                offset += batch.Count;
                batchSize = Math.Min(batchSize * 2, AzureDevOpsOrganization.WorkItemBatchSize);
            }
        }
    }

    /// <summary>Streams pages with the ids of the work items that match extra conditions, newest first.</summary>
    private async IAsyncEnumerable<List<int>> QueryWorkItemIdsAsync(
        string conditions,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Queries have no paging, so continue below the last id that was seen.
        for (var lastId = int.MaxValue; ;)
        {
            var query = $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.Id] < {lastId}{conditions} ORDER BY [System.Id] DESC";
            var result = await organization.Api.PostAsync<QueryResultDto>(
                $"{ApiPath}/wit/wiql?$top={AzureDevOpsOrganization.WorkItemBatchSize}&api-version=7.1",
                new { query },
                cancellationToken).ConfigureAwait(false);
            if (result.WorkItems.Count == 0)
                yield break;

            var ids = result.WorkItems.Select(item => item.Id).ToList();
            yield return ids;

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

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IWorkItem> GetWorkItemsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        FindWorkItemsByCommitAsync(Parsing.CommitHash(commitHash, 40, 40), cancellationToken);

    /// <summary>
    /// Links contain the repository, so without one, this looks for links to the commit in every repository in the project.
    /// </summary>
    private async IAsyncEnumerable<IWorkItem> FindWorkItemsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var repositoryIds = repository is null ? await GetRepositoryIdsAsync(cancellationToken).ConfigureAwait(false) : [repository.Id];
        var ids = new List<int>();
        for (var offset = 0; offset < repositoryIds.Count; offset += ArtifactBatchSize)
        {
            var artifactUris = repositoryIds
                .Skip(offset)
                .Take(ArtifactBatchSize)
                .Select(id => $"vstfs:///Git/Commit/{project.Id}%2F{id}%2F{hash}")
                .ToList();
            var result = await organization.Api.PostAsync<ArtifactQueryResultDto>(
                $"{ApiPath}/wit/artifacturiquery?api-version=7.1", new { artifactUris }, cancellationToken).ConfigureAwait(false);
            ids.AddRange(result.ArtifactUrisQueryResult.Values.SelectMany(items => items).Select(item => item.Id));
        }

        await foreach (var item in organization.GetWorkItemsAsync([.. ids.Distinct()], project.Name, cancellationToken).ConfigureAwait(false))
            yield return item;
    }

    public IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        PullRequestState? state = null, CancellationToken cancellationToken = default) =>
        ListPullRequestsAsync(state, string.Empty, cancellationToken);

    // Not an iterator itself, so that an invalid name is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsBySourceBranchAsync(
        string branch, PullRequestState? state = null, CancellationToken cancellationToken = default)
    {
        var refName = AzureDevOpsPullRequest.BranchPrefix + Parsing.BranchName(branch);
        return ListPullRequestsAsync(state, $"&searchCriteria.sourceRefName={Uri.EscapeDataString(refName)}", cancellationToken);
    }

    /// <summary>Streams the pull requests that match extra search criteria, which each start with an ampersand.</summary>
    private async IAsyncEnumerable<IPullRequest> ListPullRequestsAsync(
        PullRequestState? state,
        string criteria,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var status = state switch
        {
            PullRequestState.Open => "active",
            PullRequestState.Merged => "completed",
            PullRequestState.Closed => "abandoned",
            _ => "all",
        };

        var scope = repository is null ? string.Empty : $"/repositories/{repository.Id}";
        for (var skip = 0; ;)
        {
            var page = await organization.Api.GetAsync<ListDto<PullRequestDto>>(
                $"{ApiPath}/git{scope}/pullrequests?searchCriteria.status={status}{criteria}&$top={PullRequestPageSize}&$skip={skip}&api-version=7.1",
                cancellationToken).ConfigureAwait(false);

            foreach (var listed in page.Value)
                yield return await CreatePullRequestAsync(listed, cancellationToken).ConfigureAwait(false);

            if (page.Value.Count < PullRequestPageSize)
                yield break;

            skip += PullRequestPageSize;
        }
    }

    public async Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default)
    {
        var pull = await FindPullRequestAsync(Parsing.ItemNumber(id), cancellationToken).ConfigureAwait(false);
        return pull is null || (repository is not null && pull.Repository.Id != repository.Id)
            ? null
            : new AzureDevOpsPullRequest(organization, project, pull);
    }

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        // Azure DevOps rejects anything but full SHA-1 hashes.
        FindPullRequestsByCommitAsync(Parsing.CommitHash(commitHash, 40, 40), cancellationToken);

    /// <summary>
    /// Azure DevOps can only look up commits per repository, so without one, this asks every repository in the project.
    /// </summary>
    private async IAsyncEnumerable<IPullRequest> FindPullRequestsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string[] items = [hash];
        var body = new { queries = new[] { new { type = "commit", items }, new { type = "lastMergeCommit", items } } };

        var ids = repository is null ? await GetRepositoryIdsAsync(cancellationToken).ConfigureAwait(false) : [repository.Id];
        var found = new Dictionary<int, PullRequestDto>();
        for (var offset = 0; offset < ids.Count; offset += MaxConcurrentQueries)
        {
            var responses = await Task.WhenAll(ids.Skip(offset).Take(MaxConcurrentQueries).Select(id =>
                organization.Api.PostAsync<PullRequestQueryDto>(
                    $"{ApiPath}/git/repositories/{id}/pullrequestquery?api-version=7.1", body, cancellationToken))).ConfigureAwait(false);

            // Both queries can find the same pull request.
            foreach (var pull in responses.SelectMany(response => response.Results).SelectMany(result => result.Values).SelectMany(pulls => pulls))
                found[pull.PullRequestId] = pull;
        }

        foreach (var pull in found.Values.OrderByDescending(pull => pull.PullRequestId))
            yield return await CreatePullRequestAsync(pull, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<string>> GetRepositoryIdsAsync(CancellationToken cancellationToken)
    {
        var repositories = await organization.Api.GetAsync<ListDto<RepositoryDto>>(
            $"{ApiPath}/git/repositories?api-version=7.1", cancellationToken).ConfigureAwait(false);

        // Azure DevOps lists disabled repositories, but responds to requests for them as if they don't exist.
        return [.. repositories.Value.Where(listed => !listed.IsDisabled).Select(listed => listed.Id)];
    }

    private async Task<IPullRequest> CreatePullRequestAsync(PullRequestDto listed, CancellationToken cancellationToken)
    {
        var pull = listed.Description?.Length >= ListedDescriptionLength
            ? await FindPullRequestAsync(listed.PullRequestId, cancellationToken).ConfigureAwait(false) ?? listed
            : listed;
        return new AzureDevOpsPullRequest(organization, project, pull);
    }

    private Task<PullRequestDto?> FindPullRequestAsync(int id, CancellationToken cancellationToken) =>
        organization.Api.FindAsync<PullRequestDto>($"{ApiPath}/git/pullrequests/{id}?api-version=7.1", cancellationToken);
}
