using BoardHub.Core.Internal;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BoardHub.Gitea.Internal;

/// <summary>Finds the issues that a pull request or commit closes, which Gitea only exposes from the side of the issue.</summary>
internal static class GiteaLinks
{
    private const string Path = @"(?<path>(?!\.\.?/)[a-z0-9_.-]+/(?!\.\.?[#!/])[a-z0-9_.-]+)";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    /// <summary>Code in Markdown, whether in a block or in the middle of a line.</summary>
    private static readonly Regex Code = new(@"(?<!`)(`+)(?!`).+?(?<!`)\1(?!`)", RegexOptions.Singleline | RegexOptions.CultureInvariant, Timeout);

    /// <summary>
    /// The default keywords, which instances can change, with the references they apply to: "Fixes #1", "closes: owner/repository#1"
    /// or the address of an issue. Every issue needs its own keyword. References to pull requests are included, as these can
    /// only be told apart by requesting them.
    /// </summary>
    private static readonly Regex ClosingReference = new(
        $@"(?<![^\s(\[])(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?):? (?:{Path}?[#!]|(?<root>https?://[^\s#?]+?/){Path}/(?:issues|pulls)/)(?<number>[0-9]{{1,9}})(?=[\s)\]'""]|[:;,.?!](?:\s|$)|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        Timeout);

    /// <summary>Finds the references that close an issue. Those to other instances are left out.</summary>
    /// <param name="text">The text to search, such as the message of a commit.</param>
    /// <param name="repository">The repository with the text.</param>
    public static IEnumerable<(string WorkspacePath, int Number)> FindClosingReferences(string text, RepositoryDto repository)
    {
        // The address of a repository is that of the instance, followed by its path.
        var root = repository.HtmlUrl.Substring(0, Math.Max(0, repository.HtmlUrl.Length - repository.FullName.Length));
        return ClosingReference.Matches(text)
            .Cast<Match>()
            .Where(match => !match.Groups["root"].Success || match.Groups["root"].Value.Equals(root, StringComparison.OrdinalIgnoreCase))
            .Select(match => (
                match.Groups["path"] is { Success: true } path ? path.Value : repository.FullName,
                int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture)));
    }

    /// <summary>Like <see cref="FindClosingReferences"/>, for Markdown, in which references in code don't count.</summary>
    public static IEnumerable<(string WorkspacePath, int Number)> FindClosingReferencesInMarkdown(string? text, RepositoryDto repository) =>
        FindClosingReferences(Code.Replace(text ?? string.Empty, "`"), repository);

    /// <summary>Gets the issues behind references, leaving out pull requests and what can't be read.</summary>
    public static async Task<IEnumerable<IssueDto>> GetIssuesAsync(
        WebApiClient api, IEnumerable<(string WorkspacePath, int Number)> references, CancellationToken cancellationToken)
    {
        var issues = await Task.WhenAll(references.Distinct().Select(reference => api.FindAsync<IssueDto>(
            $"repos/{reference.WorkspacePath}/issues/{reference.Number}", cancellationToken))).ConfigureAwait(false);
        return issues.OfType<IssueDto>().Where(issue => issue.PullRequest is null);
    }
}
