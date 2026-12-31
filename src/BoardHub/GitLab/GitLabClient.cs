using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace BoardHub.GitLab;

/// <summary>
/// Combines the two APIs of an instance. Work items come from GraphQL, as only that has every type, their hierarchy and the
/// epics of groups, and allows reading comments anonymously. Everything else comes from REST. Thread-safe.
/// </summary>
/// <param name="rest">Sends requests to the REST API.</param>
/// <param name="graphQL">Sends queries to the GraphQL API.</param>
/// <param name="root">The normalized address of the instance.</param>
internal sealed class GitLabClient(WebApiClient rest, WebApiClient graphQL, Uri root)
{
    /// <summary>The fields of a page that are needed to get the next one.</summary>
    public const string PageInfo = "pageInfo { hasNextPage endCursor }";

    /// <summary>
    /// The fields of <see cref="WorkItemDto"/> that every work item needs. Lists have at most 100 elements by default, which no
    /// realistic work item exceeds.
    /// </summary>
    public const string WorkItemFields = """
        iid webUrl title description state createdAt updatedAt closedAt
        author { username } workItemType { name } namespace { fullPath }
        features {
          labels { labels { nodes { title } } }
          assignees { assignees { nodes { username } } }
          milestone { milestone { title } }
        }
        """;

    /// <summary>
    /// A page of discussions. GitLab returns at most 100 comments for each, which no realistic discussion exceeds.
    /// </summary>
    public const string Discussions = $$"""
        discussions(first: 100, after: $after) {
          {{PageInfo}}
          nodes {
            resolvable resolved
            notes { nodes { body createdAt system author { username } position { filePath newLine oldLine } } }
          }
        }
        """;

    public WebApiClient Rest => rest;

    public Uri Root => root;

    /// <summary>Gets a work item of a project or group, or null when it does not exist or can't be read.</summary>
    public Task<IWorkItem?> FindWorkItemAsync(string workspacePath, int number, CancellationToken cancellationToken) =>
        FindWorkItemAsync(workspacePath, number.ToString(CultureInfo.InvariantCulture), cancellationToken);

    public async Task<IWorkItem?> FindWorkItemAsync(string workspacePath, string number, CancellationToken cancellationToken)
    {
        var item = await QueryWorkItemAsync(
            workspacePath, number, WorkItemFields, item => item, cancellationToken).ConfigureAwait(false);
        return item is null ? null : new GitLabWorkItem(this, item);
    }

    /// <summary>Gets a merge request, or null when it does not exist or can't be read.</summary>
    public async Task<IPullRequest?> FindPullRequestAsync(string workspacePath, string number, CancellationToken cancellationToken)
    {
        var pull = await rest.FindAsync<MergeRequestDto>(
            $"projects/{Uri.EscapeDataString(workspacePath)}/merge_requests/{number}", cancellationToken).ConfigureAwait(false);
        return pull is null ? null : new GitLabPullRequest(this, pull);
    }

    /// <summary>Gets something from a work item, or null when either does not exist or can't be read.</summary>
    /// <param name="workspacePath">The path of the project or group with the work item.</param>
    /// <param name="number">The number of the work item.</param>
    /// <param name="selection">The fields to request.</param>
    /// <param name="getResult">Gets the result from those fields.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public Task<T?> QueryWorkItemAsync<T>(
        string workspacePath, string number, string selection, Func<WorkItemDto, T?> getResult, CancellationToken cancellationToken)
        where T : class =>
        QueryAsync(
            $$"""
            query($path: ID!, $number: String!) {
              namespace(fullPath: $path) { workItem(iid: $number) { {{selection}} } }
            }
            """,
            new() { ["path"] = workspacePath, ["number"] = number },
            data => data.Namespace?.WorkItem is { } item ? getResult(item) : null,
            cancellationToken);

    /// <summary>Streams a list that belongs to a work item.</summary>
    /// <param name="workspacePath">The path of the project or group with the work item.</param>
    /// <param name="number">The number of the work item.</param>
    /// <param name="selection">The features to request, with a list that starts after the variable "after".</param>
    /// <param name="getPage">Gets the list from those features.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public IAsyncEnumerable<T> QueryWorkItemPagesAsync<T>(
        string workspacePath,
        string number,
        string selection,
        Func<FeaturesDto, ConnectionDto<T>?> getPage,
        CancellationToken cancellationToken)
        where T : class =>
        QueryPagesAsync(
            $$"""
            query($path: ID!, $number: String!, $after: String) {
              namespace(fullPath: $path) { workItem(iid: $number) { features { {{selection}} } } }
            }
            """,
            new() { ["path"] = workspacePath, ["number"] = number },
            data => data.Namespace?.WorkItem?.Features is { } features ? getPage(features) : null,
            cancellationToken);

    /// <summary>Streams the elements of all pages of a list, leaving out the ones that can't be read.</summary>
    /// <param name="query">The query, with a list that starts after the variable "after".</param>
    /// <param name="variables">The other variables of the query.</param>
    /// <param name="getPage">Gets the list from the response, or null when what it belongs to does not exist.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public async IAsyncEnumerable<T> QueryPagesAsync<T>(
        string query,
        Dictionary<string, object?> variables,
        Func<QueryDataDto, ConnectionDto<T>?> getPage,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where T : class
    {
        for (string? after = null; ;)
        {
            var page = await QueryAsync(query, new(variables) { ["after"] = after }, getPage, cancellationToken).ConfigureAwait(false);
            foreach (var node in (page?.Nodes ?? []).OfType<T>())
                yield return node;

            if (page?.PageInfo is not { HasNextPage: true, EndCursor: { } next })
                yield break;

            after = next;
        }
    }

    private async Task<T?> QueryAsync<T>(
        string query, Dictionary<string, object?> variables, Func<QueryDataDto, T?> getResult, CancellationToken cancellationToken)
        where T : class
    {
        // GraphQL reports failures in a successful response. Like with REST, what does not exist is not cached either.
        var response = await graphQL.PostAsync<QueryResponseDto>(
            "graphql",
            new { query, variables },
            cancellationToken,
            isCacheable: response => response is { Data: { } data, Errors: null or { Count: 0 } } && getResult(data) is not null).ConfigureAwait(false);

        return response is { Data: { } result, Errors: null or { Count: 0 } }
            ? getResult(result)
            : throw new PlatformException($"GitLab rejected a query: {response.Errors?.FirstOrDefault()?.Message ?? "no details"}");
    }
}
