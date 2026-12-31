using System.Globalization;

namespace BoardHub.Core.Internal;

/// <summary>
/// Collects what is linked to an item from several sources, and combines everything that is about the same linked item.
/// </summary>
/// <typeparam name="TItem">The type of the linked items.</typeparam>
/// <typeparam name="TRelationships">The flags that tell how the items are linked.</typeparam>
/// <param name="filter">The relationships that were asked for; all others are ignored.</param>
/// <param name="source">The item itself when it has the same type as the linked ones, as mentions of itself are no links.</param>
internal sealed class LinkCollector<TItem, TRelationships>(TRelationships filter, IWorkspaceItem? source = null)
    where TItem : class, IWorkspaceItem
    where TRelationships : struct, Enum
{
    private readonly int _filter = ToFlags(filter);
    private readonly List<(string Key, string WorkspacePath, string Id, TItem? Item, int Flags)> _links = [];

    /// <summary>Whether any of the relationships was asked for, so that it makes sense to request them.</summary>
    public bool Wants(TRelationships relationships) => (_filter & ToFlags(relationships)) != 0;

    public void Add(TRelationships relationships, TItem item) => Add(relationships, item.WorkspacePath, item.Id, item);

    /// <summary>Adds an item that still has to be requested, unless another source has it.</summary>
    public void Add(TRelationships relationships, string workspacePath, string id) => Add(relationships, workspacePath, id, null);

    /// <summary>Gets every linked item once, in the order they were added.</summary>
    /// <param name="findAsync">Gets an item by its workspace and id, or null when it can't be read or has another type.</param>
    public async Task<IEnumerable<(TItem Item, TRelationships Relationships)>> ResolveAsync(Func<string, string, Task<TItem?>> findAsync)
    {
        var self = source is null ? null : GetKey(source.WorkspacePath, source.Id);
        var found = await Task.WhenAll(_links
            .Where(link => link.Key != self)
            .GroupBy(link => link.Key)
            .Select(async links => (
                Item: links.Select(link => link.Item).FirstOrDefault(item => item is not null)
                    ?? await findAsync(links.First().WorkspacePath, links.First().Id).ConfigureAwait(false),
                Flags: links.Aggregate(0, (flags, link) => flags | link.Flags)))).ConfigureAwait(false);

        // References can use the old path of a workspace that was renamed, so only now is certain which ones are the same.
        return found
            .Where(link => link.Item is not null)
            .GroupBy(link => GetKey(link.Item!.WorkspacePath, link.Item.Id))
            .Where(links => links.Key != self)
            .Select(links => (
                links.First().Item!,
                (TRelationships)Enum.ToObject(typeof(TRelationships), links.Aggregate(0, (flags, link) => flags | link.Flags))));
    }

    private void Add(TRelationships relationships, string workspacePath, string id, TItem? item)
    {
        if ((ToFlags(relationships) & _filter) is not 0 and var flags)
            _links.Add((GetKey(workspacePath, id), workspacePath, id, item, flags));
    }

    // Paths are not case-sensitive, and can be typed by users.
    private static string GetKey(string workspacePath, string id) => $"{workspacePath.ToUpperInvariant()} {id}";

    private static int ToFlags(TRelationships relationships) => Convert.ToInt32(relationships, CultureInfo.InvariantCulture);
}
