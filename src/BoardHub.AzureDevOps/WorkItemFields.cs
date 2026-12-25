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

    /// <summary>Bugs have reproduction steps where other types have a description.</summary>
    public string? Description => Text("System.Description") ?? ReproductionSteps;

    public string? ReproductionSteps => Text(ReproductionStepsName);

    public string? AcceptanceCriteria => Text(AcceptanceCriteriaName);

    public string? Iteration => Text("System.IterationPath");

    public string? Area => Text("System.AreaPath");

    public int? Priority =>
        fields.TryGetValue("Microsoft.VSTS.Common.Priority", out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var priority)
            ? priority
            : null;

    public string? CreatedBy => Identity("System.CreatedBy");

    public string? AssignedTo => Identity("System.AssignedTo");

    public IReadOnlyList<string> GetTags() =>
        [.. (Text("System.Tags") ?? string.Empty).Split(';').Select(tag => tag.Trim()).Where(tag => tag.Length > 0)];

    public DateTime CreatedDate => Date("System.CreatedDate") ?? default;

    public DateTime ChangedDate => Date("System.ChangedDate") ?? default;

    public DateTime? ClosedDate => Date("Microsoft.VSTS.Common.ClosedDate");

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
