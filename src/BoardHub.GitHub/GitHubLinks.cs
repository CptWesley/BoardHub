using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BoardHub.GitHub;

/// <summary>
/// Finds which issues and pull requests are linked. The REST API does not expose that, so this asks GraphQL; the contents of
/// the linked items still come from REST.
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

    // 100 is the most GitHub returns per page; no realistic issue or pull request has more links than that.
    private const string Nodes = "{ nodes { number repository { nameWithOwner } } }";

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

    /// <summary>Gets the issues that merging a pull request closes.</summary>
    public static Task<IReadOnlyList<LinkDto>> GetClosingIssuesAsync(
        WebApiClient api, string workspacePath, int number, CancellationToken cancellationToken) =>
        QueryAsync(
            api,
            workspacePath,
            number,
            $"pullRequest(number: $number) {{ closingIssuesReferences(first: 100) {Nodes} }}",
            repository => repository.PullRequest?.ClosingIssuesReferences,
            cancellationToken);

    /// <summary>Gets the pull requests that close an issue when merged. GitHub leaves out merged and closed ones by default.</summary>
    public static Task<IReadOnlyList<LinkDto>> GetClosingPullRequestsAsync(
        WebApiClient api, string workspacePath, int number, CancellationToken cancellationToken) =>
        QueryAsync(
            api,
            workspacePath,
            number,
            $"issue(number: $number) {{ closedByPullRequestsReferences(first: 100, includeClosedPrs: true) {Nodes} }}",
            repository => repository.Issue?.ClosedByPullRequestsReferences,
            cancellationToken);

    private static async Task<IReadOnlyList<LinkDto>> QueryAsync(
        WebApiClient api,
        string workspacePath,
        int number,
        string selection,
        Func<LinksRepositoryDto, LinkConnectionDto?> getLinks,
        CancellationToken cancellationToken)
    {
        var query = $$"""
            query($owner: String!, $name: String!, $number: Int!) {
              repository(owner: $owner, name: $name) { {{selection}} }
            }
            """;
        var (owner, name) = Parsing.WorkspacePath(workspacePath, "owner/repository");
        var response = await api.PostAsync<LinksResponseDto>(
            "graphql",
            new { query, variables = new { owner, name, number } },
            cancellationToken,
            isCacheable: response => FindLinks(response) is not null).ConfigureAwait(false);

        return FindLinks(response) is { } links
            ? [.. links.OfType<LinkDto>()]
            : throw new PlatformException(
                $"GitHub did not return the linked items: {response.Errors?.FirstOrDefault()?.Message ?? "no details"}");

        // GraphQL reports failures in a successful response. Items that can't be read are null, next to an error for each.
        List<LinkDto?>? FindLinks(LinksResponseDto response) =>
            response.Data?.Repository is { } repository ? getLinks(repository)?.Nodes : null;
    }
}
