using System.Text.Json;

namespace BoardHub.AzureDevOps;

/// <summary>Typed access to the fields of a work item. Azure DevOps leaves out fields without a value.</summary>
internal sealed class WorkItemFields(IReadOnlyDictionary<string, JsonElement> fields)
{
    public const string AcceptanceCriteriaName = "Microsoft.VSTS.Common.AcceptanceCriteria";
    public const string ReproductionStepsName = "Microsoft.VSTS.TCM.ReproSteps";

    public string Project => Text("System.TeamProject") ?? string.Empty;

    public string Type => Text("System.WorkItemType") ?? string.Empty;

    public string State => Text("System.State") ?? string.Empty;

    public string Title => Text("System.Title") ?? string.Empty;

    public string? StateReason => Text("System.Reason");

    /// <summary>
    /// Everything that describes the item, which other vendors keep in a single text. Projects choose between HTML and Markdown
    /// per field, so the headings are HTML, which is valid in both; Markdown needs the empty lines around them.
    /// </summary>
    public string? GetDescription()
    {
        string?[] sections =
        [
            Text("System.Description"),
            Section("Repro Steps", ReproductionStepsName),
            Section("Acceptance Criteria", AcceptanceCriteriaName),
        ];
        var description = string.Join("\n\n", sections.Where(section => !string.IsNullOrWhiteSpace(section)));
        return description.Length == 0 ? null : description;
    }

    public string? Iteration => Text("System.IterationPath");

    public string? Area => Text("System.AreaPath");

    public string? Priority =>
        fields.TryGetValue("Microsoft.VSTS.Common.Priority", out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetRawText()
            : null;

    public string? CreatedBy => Identity("System.CreatedBy");

    public string? AssignedTo => Identity("System.AssignedTo");

    public IReadOnlyList<string> GetTags() =>
        [.. (Text("System.Tags") ?? string.Empty).Split(';').Select(tag => tag.Trim()).Where(tag => tag.Length > 0)];

    public DateTime CreatedDate => Date("System.CreatedDate") ?? default;

    public DateTime ChangedDate => Date("System.ChangedDate") ?? default;

    public DateTime? ClosedDate => Date("Microsoft.VSTS.Common.ClosedDate");

    private string? Section(string heading, string name) =>
        Text(name) is { } text && !string.IsNullOrWhiteSpace(text) ? $"<h2>{heading}</h2>\n\n{text}" : null;

    private string? Text(string name) =>
        fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private DateTime? Date(string name) =>
        fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String && value.TryGetDateTime(out var date)
            ? date
            : null;

    private string? Identity(string name) =>
        fields.TryGetValue(name, out var value)
        && value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty("displayName", out var displayName)
            ? displayName.GetString()
            : null;
}
