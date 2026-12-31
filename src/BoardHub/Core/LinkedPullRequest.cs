namespace BoardHub.Core;

/// <summary>A pull request that is linked to a work item.</summary>
/// <param name="pullRequest">The linked pull request.</param>
/// <param name="relationships">What the pull request does to the work item.</param>
public sealed class LinkedPullRequest(IPullRequest pullRequest, PullRequestRelationships relationships)
{
    /// <summary>The linked pull request.</summary>
    public IPullRequest PullRequest { get; } = pullRequest;

    /// <summary>What the pull request does to the work item. Only has relationships that were asked for.</summary>
    public PullRequestRelationships Relationships { get; } = relationships;
}
