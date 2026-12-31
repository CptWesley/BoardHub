namespace BoardHub.Core;

/// <summary>
/// What a linked work item is to the work item it was requested from: <see cref="Parent"/> is the parent of that item,
/// <see cref="Blocker"/> blocks it, and so on. Items can be linked in several ways at once.
/// </summary>
[Flags]
public enum WorkItemRelationships
{
    /// <summary>Not linked.</summary>
    None = 0,

    /// <summary>The linked item is directly above this one in the hierarchy.</summary>
    Parent = 1 << 0,

    /// <summary>The linked item is directly below this one in the hierarchy.</summary>
    Child = 1 << 1,

    /// <summary>The linked item blocks this one; Azure DevOps calls this a predecessor.</summary>
    Blocker = 1 << 2,

    /// <summary>The linked item is blocked by this one; Azure DevOps calls this a successor.</summary>
    Blocked = 1 << 3,

    /// <summary>The linked item is a duplicate of this one.</summary>
    Duplicate = 1 << 4,

    /// <summary>The linked item is the one that this one is a duplicate of.</summary>
    Original = 1 << 5,

    /// <summary>The linked item mentions this one in its description or comments.</summary>
    Mentioning = 1 << 6,

    /// <summary>The linked item is mentioned in the description or comments of this one.</summary>
    Mentioned = 1 << 7,

    /// <summary>The linked item has this one in a task list.</summary>
    Tracking = 1 << 8,

    /// <summary>The linked item is in a task list of this one.</summary>
    Tracked = 1 << 9,

    /// <summary>The linked item is a test of this one.</summary>
    Test = 1 << 10,

    /// <summary>The linked item is tested by this one.</summary>
    Tested = 1 << 11,

    /// <summary>The linked item affects this one.</summary>
    Affecting = 1 << 12,

    /// <summary>The linked item is affected by this one.</summary>
    Affected = 1 << 13,

    /// <summary>The linked item is a test case that uses the shared steps or parameters in this one.</summary>
    Using = 1 << 14,

    /// <summary>The linked item has shared steps or parameters that this one uses.</summary>
    Used = 1 << 15,

    /// <summary>The linked item was moved or promoted, which created this one.</summary>
    MoveSource = 1 << 16,

    /// <summary>The linked item was created by moving or promoting this one.</summary>
    MoveTarget = 1 << 17,

    /// <summary>The linked item was cloned, which created this one.</summary>
    CloneSource = 1 << 18,

    /// <summary>The linked item was created by cloning this one.</summary>
    CloneTarget = 1 << 19,

    /// <summary>The items are linked in any other way, such as with a custom type of link.</summary>
    Related = 1 << 20,

    /// <summary>Every relationship.</summary>
    All = (1 << 21) - 1,
}
