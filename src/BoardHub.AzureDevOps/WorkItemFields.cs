using System.Text.Json;

namespace BoardHub.AzureDevOps;

/// <summary>Typed access to the fields of a work item. Azure DevOps leaves out fields without a value.</summary>
internal sealed class WorkItemFields(IReadOnlyDictionary<string, JsonElement> fields)
{
    public string Project => Text("System.TeamProject") ?? string.Empty;

    public string Type => Text("System.WorkItemType") ?? string.Empty;

    public string State => Text("System.State") ?? string.Empty;

    public string Title => Text("System.Title") ?? string.Empty;

    /// <summary>Bugs have reproduction steps where other types have a description.</summary>
    public string? Description => Text("System.Description") ?? Text("Microsoft.VSTS.TCM.ReproSteps");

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
