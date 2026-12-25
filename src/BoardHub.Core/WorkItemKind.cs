namespace BoardHub.Core;

/// <summary>The types of work items, as far as vendors have them in common.</summary>
public enum WorkItemKind
{
    /// <summary>A type without vendor-agnostic equivalent; see <see cref="IWorkItem.KindName"/>.</summary>
    Other,

    /// <summary>An issue, which includes every GitHub issue without a type.</summary>
    Issue,

    /// <summary>A large body of work, usually split into smaller items.</summary>
    Epic,

    /// <summary>A piece of functionality.</summary>
    Feature,

    /// <summary>A user story, or its equivalent: a product backlog item or requirement on Azure DevOps.</summary>
    Story,

    /// <summary>A concrete piece of work to do.</summary>
    Task,

    /// <summary>A defect to fix.</summary>
    Bug,
}
