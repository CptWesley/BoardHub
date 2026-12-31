using BoardHub.Core;

namespace BoardHub.Tests;

/// <summary>Describes linked items as "workspace id: relationships", so that tests can compare them at once.</summary>
internal static class LinkExtensions
{
    public static async Task<List<string>> DescribeAsync(this IAsyncEnumerable<LinkedWorkItem> links) =>
        await links.Select(link => Describe(link.WorkItem, link.Relationships)).ToListAsync(TestContext.Current.CancellationToken);

    public static async Task<List<string>> DescribeAsync(this IAsyncEnumerable<LinkedPullRequest> links) =>
        await links.Select(link => Describe(link.PullRequest, link.Relationships)).ToListAsync(TestContext.Current.CancellationToken);

    public static async Task<List<string>> DescribeAsync(this IAsyncEnumerable<PullRequestWorkItem> links) =>
        await links.Select(link => Describe(link.WorkItem, link.Relationships)).ToListAsync(TestContext.Current.CancellationToken);

    private static string Describe(IWorkspaceItem item, Enum relationships) => $"{item.WorkspacePath} {item.Id}: {relationships}";
}
