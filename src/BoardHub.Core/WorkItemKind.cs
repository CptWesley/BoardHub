namespace BoardHub.Core;

public enum WorkItemKind
{
    /// <summary>A type without vendor-agnostic equivalent; see <see cref="IWorkItem.KindName"/>.</summary>
    Other,
    Issue,
    Epic,
    Feature,
    Story,
    Task,
    Bug,
}
