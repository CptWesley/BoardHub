using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace BoardHub.AzureDevOps;

/// <summary>Tells how items are linked, and finds what texts refer to, which Azure DevOps does not expose.</summary>
internal static class AzureDevOpsLinks
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    private static readonly Regex Tag = new("<[^>]*>", RegexOptions.CultureInvariant, Timeout);

    /// <summary>"#1" for a work item or "!1" for a pull request.</summary>
    private static readonly Regex Reference = new(
        @"(?<![\w#!&/.-])(?<!\]\()(?:#|(?<pull>!))(?<number>[0-9]{1,9})\b", RegexOptions.CultureInvariant, Timeout);

    /// <summary>The address of a work item or pull request, which is also what references become in HTML.</summary>
    private static readonly Regex Address = new(
        @"https?://[^\s""'<>()]+?/(?:_workitems/edit|(?<pull>pullrequest))/(?<number>[0-9]{1,9})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        Timeout);

    /// <summary>
    /// Gets what the item behind a link is to the item with the link, or nothing when the link leads to something else than a
    /// work item in the same organization.
    /// </summary>
    public static WorkItemRelationships GetRelationship(string linkType) => linkType switch
    {
        "System.LinkTypes.Hierarchy-Reverse" => WorkItemRelationships.Parent,
        "System.LinkTypes.Hierarchy-Forward" => WorkItemRelationships.Child,
        "System.LinkTypes.Dependency-Reverse" => WorkItemRelationships.Blocker,
        "System.LinkTypes.Dependency-Forward" => WorkItemRelationships.Blocked,
        "System.LinkTypes.Duplicate-Reverse" => WorkItemRelationships.Original,
        "System.LinkTypes.Duplicate-Forward" => WorkItemRelationships.Duplicate,
        "Microsoft.VSTS.Common.TestedBy-Reverse" => WorkItemRelationships.Tested,
        "Microsoft.VSTS.Common.TestedBy-Forward" => WorkItemRelationships.Test,
        "Microsoft.VSTS.Common.Affects-Reverse" => WorkItemRelationships.Affecting,
        "Microsoft.VSTS.Common.Affects-Forward" => WorkItemRelationships.Affected,
        "Microsoft.VSTS.TestCase.SharedStepReferencedBy-Reverse" => WorkItemRelationships.Used,
        "Microsoft.VSTS.TestCase.SharedStepReferencedBy-Forward" => WorkItemRelationships.Using,
        "Microsoft.VSTS.TestCase.SharedParameterReferencedBy-Reverse" => WorkItemRelationships.Used,
        "Microsoft.VSTS.TestCase.SharedParameterReferencedBy-Forward" => WorkItemRelationships.Using,
        "ArtifactLink" or "AttachedFile" or "Hyperlink" => WorkItemRelationships.None,

        // The ids of work items in other organizations mean something else here.
        _ when linkType.StartsWith("System.LinkTypes.Remote.", StringComparison.Ordinal) => WorkItemRelationships.None,

        // Projects can define their own types.
        _ => WorkItemRelationships.Related,
    };

    /// <summary>Finds the work items and pull requests a text mentions. Those in other organizations are left out.</summary>
    /// <param name="text">The text, which is HTML or Markdown.</param>
    /// <param name="organization">The address of the organization.</param>
    public static IEnumerable<(int Id, bool IsPullRequest)> FindReferences(string? text, Uri organization)
    {
        var content = Markdown.RemoveCode(text);
        var plainText = WebUtility.HtmlDecode(Tag.Replace(content, " "));
        return Address.Matches(content)
            .Cast<Match>()
            .Where(match => match.Value.StartsWith($"{organization.AbsoluteUri}/", StringComparison.OrdinalIgnoreCase))
            .Concat(Reference.Matches(plainText).Cast<Match>())
            .Select(match => (int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture), match.Groups["pull"].Success));
    }
}
