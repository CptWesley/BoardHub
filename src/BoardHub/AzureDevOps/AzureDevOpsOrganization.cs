using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace BoardHub.AzureDevOps;

/// <summary>What the workspaces and items of one organization, or collection of a server, share. Thread-safe.</summary>
/// <param name="api">Sends the requests.</param>
/// <param name="root">The normalized address of the instance.</param>
/// <param name="name">The name of the organization or collection.</param>
internal sealed class AzureDevOpsOrganization(WebApiClient api, Uri root, string name)
{
    /// <summary>The most work items Azure DevOps returns per request.</summary>
    public const int WorkItemBatchSize = 200;

    private readonly ConcurrentDictionary<string, List<WorkItemTypeDto>> _workItemTypes = new(StringComparer.OrdinalIgnoreCase);

    public WebApiClient Api => api;

    public string Name => name;

    /// <summary>The path of the organization or one of its projects, relative to the instance.</summary>
    public string UrlPath(string? project = null) =>
        project is null ? Uri.EscapeDataString(name) : $"{Uri.EscapeDataString(name)}/{Uri.EscapeDataString(project)}";

    /// <summary>
    /// The path for requests that can reach every project. Azure DevOps only allows anonymous ones for a single project, so these
    /// don't reach further than the given one.
    /// </summary>
    public string SharedPath(string project) => UrlPath(api.IsAnonymous ? project : null);

    /// <summary>The address of the organization, without a slash at the end.</summary>
    public Uri Address { get; } = new(root, Uri.EscapeDataString(name));

    public Uri WebUrl(string project, string relativePath = "") => new(root, UrlPath(project) + relativePath);

    /// <summary>Gets the types and their states, which every project can customize.</summary>
    public async Task<List<WorkItemTypeDto>> GetWorkItemTypesAsync(string project, CancellationToken cancellationToken)
    {
        // Concurrent callers may both request the types, which is harmless; a cached task would also cache failures.
        if (_workItemTypes.TryGetValue(project, out var cached))
            return cached;

        var types = await api.GetAsync<ListDto<WorkItemTypeDto>>(
            $"{UrlPath(project)}/_apis/wit/workitemtypes?api-version=7.1", cancellationToken).ConfigureAwait(false);
        return _workItemTypes.GetOrAdd(project, types.Value);
    }

    /// <summary>Streams work items from any project in the given order, leaving out the ones that can't be read.</summary>
    /// <param name="ids">The ids of the work items.</param>
    /// <param name="project">The only project to read from when access is anonymous.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public async IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(
        IReadOnlyList<int> ids,
        string project,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var offset = 0; offset < ids.Count; offset += WorkItemBatchSize)
        {
            var batch = ids.Skip(offset).Take(WorkItemBatchSize).ToList();
            var body = new Dictionary<string, object>
            {
                ["ids"] = batch,
                ["$expand"] = "relations",
                ["errorPolicy"] = "omit",
            };
            var result = await api.PostAsync<ListDto<WorkItemDto?>>(
                $"{SharedPath(project)}/_apis/wit/workitemsbatch?api-version=7.1", body, cancellationToken).ConfigureAwait(false);

            var byId = result.Value.OfType<WorkItemDto>().ToDictionary(item => item.Id);
            foreach (var id in batch)
            {
                if (byId.TryGetValue(id, out var item))
                    yield return await CreateWorkItemAsync(item, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task<IWorkItem> CreateWorkItemAsync(WorkItemDto item, CancellationToken cancellationToken)
    {
        var fields = new WorkItemFields(item.Fields);
        var types = await GetWorkItemTypesAsync(fields.Project, cancellationToken).ConfigureAwait(false);
        var state = types.FirstOrDefault(type => type.Name == fields.Type)?.States.FirstOrDefault(state => state.Name == fields.State);
        return new AzureDevOpsWorkItem(this, item, fields, state is null ? WorkItemState.Open : ToState(state));
    }

    public static WorkItemState ToState(WorkItemStateDto state) =>
        state.Category is "Completed" or "Removed" ? WorkItemState.Closed : WorkItemState.Open;
}
