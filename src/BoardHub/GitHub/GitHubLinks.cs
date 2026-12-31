using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BoardHub.GitHub;

/// <summary>
/// Finds which issues and pull requests are linked. The REST API does not expose that, or not on every instance, so this asks
/// GraphQL; the contents of the linked items still come from REST.
/// </summary>
internal static class GitHubLinks
{
    /// <summary>
    /// The syntax GitHub documents for closing issues: "Fixes #1", "CLOSES: #1" or "resolves owner/repository#1". Every issue
    /// needs its own keyword.
    /// </summary>
    private static readonly Regex ClosingReference = new(
        @"(?<![\w-])(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?):?\s+(?<repository>[a-z0-9-]+/(?!\.\.?#)[\w.-]+)?#(?<number>[0-9]{1,9})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// The syntax GitHub documents for mentioning issues and pull requests: "#1", "GH-1", "owner/repository#1" or an address.
    /// "[text](#1)" is a link within the page.
    /// </summary>
    private static readonly Regex Reference = new(
        @"(?<![\w/#&.-])(?:(?<!\]\()(?:(?<repository>[a-z0-9-]+/(?!\.\.?#)[\w.-]+)?#|GH-)|(?<root>https?://[^\s/]+/)(?<repository>[a-z0-9-]+/[\w.-]+)/(?:issues|pull)/)(?<number>[0-9]{1,9})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    // 100 is the most GitHub returns per page; no realistic issue or pull request has more links than that.
    private const string Nodes = $"{{ nodes {Link} }}";

    private const string Link = "{ number repository { nameWithOwner } }";

    private const string DuplicateEvents = $$"""
        timelineItems(first: 100, itemTypes: [MARKED_AS_DUPLICATE_EVENT]) {
          nodes { ... on MarkedAsDuplicateEvent { duplicate { ... on Issue { number repository { nameWithOwner } duplicateOf {{Link}} } } } }
        }
        """;

    /// <summary>
    /// Finds the references in the message of a commit that close an issue. GitHub does not expose these. They can also refer
    /// to pull requests, which GitHub does not close.
    /// </summary>
    public static IReadOnlyList<(string WorkspacePath, int Number)> FindClosingReferences(string message, string workspacePath) =>
    [
        .. ClosingReference.Matches(message)
            .Cast<Match>()
            .Select(match => (
                match.Groups["repository"] is { Success: true } repository ? repository.Value : workspacePath,
                int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture)))
            .Distinct(),
    ];

    /// <summary>Finds everything a text mentions. Whether that is an issue or a pull request only shows when requesting it.</summary>
    /// <param name="text">The text, which is Markdown.</param>
    /// <param name="workspacePath">The path of the repository with the text.</param>
    /// <param name="address">The address of the issue or pull request with the text, to recognize those of the same instance.</param>
    public static IEnumerable<(string WorkspacePath, string Id)> FindReferences(string? text, string workspacePath, Uri address)
    {
        var root = address.GetLeftPart(UriPartial.Authority) + "/";
        return Reference.Matches(Markdown.RemoveCode(text))
            .Cast<Match>()
            .Where(match => !match.Groups["root"].Success || match.Groups["root"].Value.Equals(root, StringComparison.OrdinalIgnoreCase))
            .Select(match => (
                match.Groups["repository"] is { Success: true } repository ? repository.Value : workspacePath,
                match.Groups["number"].Value.TrimStart('0')));
    }

    /// <summary>
    /// Gets the issues and pull requests that mention an item, and the text of its comments, to search for what the item itself
    /// mentions.
    /// </summary>
    public static async Task<(List<IssueDto> Sources, List<string> Comments)> GetTimelineAsync(
        WebApiClient api, string workspacePath, string id, CancellationToken cancellationToken)
    {
        var events = await api.GetAllPagesAsync<TimelineEventDto>(
            $"repos/{workspacePath}/issues/{id}/timeline?per_page=100", cancellationToken).ConfigureAwait(false);
        return (
            [.. events.Select(item => item.Source?.Issue).OfType<IssueDto>()],
            [.. events.Select(item => item.Body).OfType<string>()]);
    }

    /// <summary>Gets an issue, or null when it can't be read or is a pull request.</summary>
    public static async Task<IWorkItem?> FindWorkItemAsync(
        WebApiClient api, string workspacePath, string id, CancellationToken cancellationToken)
    {
        var issue = await api.FindAsync<IssueDto>($"repos/{workspacePath}/issues/{id}", cancellationToken).ConfigureAwait(false);
        return issue is { PullRequest: null } ? new GitHubWorkItem(api, issue) : null;
    }

    /// <summary>Gets a pull request, or null when it can't be read or is an issue.</summary>
    public static async Task<IPullRequest?> FindPullRequestAsync(
        WebApiClient api, string workspacePath, string id, CancellationToken cancellationToken)
    {
        // Only the source of a pull request can be without a repository.
        var pull = await api.FindAsync<PullRequestDto>($"repos/{workspacePath}/pulls/{id}", cancellationToken).ConfigureAwait(false);
        return pull is null ? null : new GitHubPullRequest(api, pull.Base.Repo!, pull);
    }

    /// <summary>Gets the issues that merging a pull request closes.</summary>
    public static Task<IReadOnlyList<LinkDto>> GetClosingIssuesAsync(
        WebApiClient api, string workspacePath, int number, CancellationToken cancellationToken) =>
        QueryLinksAsync(
            api,
            workspacePath,
            number,
            $"pullRequest(number: $number) {{ closingIssuesReferences(first: 100) {Nodes} }}",
            repository => repository.PullRequest?.ClosingIssuesReferences?.Nodes,
            cancellationToken);

    /// <summary>Gets the pull requests that close an issue when merged. GitHub leaves out merged and closed ones by default.</summary>
    public static Task<IReadOnlyList<LinkDto>> GetClosingPullRequestsAsync(
        WebApiClient api, string workspacePath, int number, CancellationToken cancellationToken) =>
        QueryLinksAsync(
            api,
            workspacePath,
            number,
            $"issue(number: $number) {{ closedByPullRequestsReferences(first: 100, includeClosedPrs: true) {Nodes} }}",
            repository => repository.Issue?.ClosedByPullRequestsReferences?.Nodes,
            cancellationToken);

    /// <summary>Gets the links between issues that REST does not have, or not on every instance.</summary>
    /// <param name="api">Sends the query.</param>
    /// <param name="workspacePath">The path of the repository with the issue.</param>
    /// <param name="number">The number of the issue.</param>
    /// <param name="links">Knows which relationships to request, and gets the ones that were found.</param>
    /// <param name="relationships">The relationships to get from here, as far as they were asked for.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public static async Task AddWorkItemLinksAsync(
        WebApiClient api,
        string workspacePath,
        int number,
        LinkCollector<IWorkItem, WorkItemRelationships> links,
        WorkItemRelationships relationships,
        CancellationToken cancellationToken)
    {
        (WorkItemRelationships Relationship, string Selection, Func<IssueLinksDto, IEnumerable<LinkDto?>?> GetLinks)[] sources =
        [
            (WorkItemRelationships.Parent, $"parent {Link}", issue => [issue.Parent]),
            (WorkItemRelationships.Child, $"subIssues(first: 100) {Nodes}", issue => issue.SubIssues?.Nodes),
            (WorkItemRelationships.Tracking, $"trackedInIssues(first: 100) {Nodes}", issue => issue.TrackedInIssues?.Nodes),
            (WorkItemRelationships.Tracked, $"trackedIssues(first: 100) {Nodes}", issue => issue.TrackedIssues?.Nodes),
            (WorkItemRelationships.Original, $"duplicateOf {Link}", issue => [issue.DuplicateOf]),
            (WorkItemRelationships.Duplicate, DuplicateEvents, issue => issue.TimelineItems?.Nodes?
                .Select(item => item?.Duplicate)
                .Where(duplicate => duplicate?.DuplicateOf is { } original
                    && original.Number == number
                    && original.Repository.NameWithOwner.Equals(workspacePath, StringComparison.OrdinalIgnoreCase))),
        ];
        var wanted = sources.Where(source => (source.Relationship & relationships) != 0 && links.Wants(source.Relationship)).ToList();
        if (wanted.Count == 0)
            return;

        var issue = await QueryAsync(
            api,
            workspacePath,
            number,
            $"issue(number: $number) {{ {string.Join(" ", wanted.Select(source => source.Selection))} }}",
            repository => repository.Issue,
            cancellationToken).ConfigureAwait(false);
        foreach (var (relationship, _, getLinks) in wanted)
        {
            foreach (var link in (getLinks(issue) ?? []).OfType<LinkDto>())
                links.Add(relationship, link.Repository.NameWithOwner, link.Number.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static async Task<IReadOnlyList<LinkDto>> QueryLinksAsync(
        WebApiClient api,
        string workspacePath,
        int number,
        string selection,
        Func<LinksRepositoryDto, List<LinkDto?>?> getLinks,
        CancellationToken cancellationToken)
    {
        var links = await QueryAsync(api, workspacePath, number, selection, getLinks, cancellationToken).ConfigureAwait(false);
        return [.. links.OfType<LinkDto>()];
    }

    private static async Task<T> QueryAsync<T>(
        WebApiClient api,
        string workspacePath,
        int number,
        string selection,
        Func<LinksRepositoryDto, T?> getLinks,
        CancellationToken cancellationToken)
        where T : class
    {
        var query = $$"""
            query($owner: String!, $name: String!, $number: Int!) {
              repository(owner: $owner, name: $name) { {{selection}} }
            }
            """;
        var (owner, name) = Parsing.WorkspacePath(workspacePath, "owner/repository");

        // Next to the REST API on a server, "/api/v3/" and "/api/graphql". On github.com, REST is at the root, which has no parent.
        var response = await api.PostAsync<LinksResponseDto>(
            "../graphql",
            new { query, variables = new { owner, name, number } },
            cancellationToken,
            isCacheable: response => FindLinks(response) is not null).ConfigureAwait(false);

        return FindLinks(response)
            ?? throw new PlatformException(
                $"GitHub did not return the linked items: {response.Errors?.FirstOrDefault()?.Message ?? "no details"}");

        // GraphQL reports failures in a successful response. Items that can't be read are null, next to an error for each.
        T? FindLinks(LinksResponseDto response) =>
            response.Data?.Repository is { } repository ? getLinks(repository) : null;
    }
}
