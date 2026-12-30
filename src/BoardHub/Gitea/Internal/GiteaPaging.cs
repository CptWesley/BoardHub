using BoardHub.Core.Internal;
using System.Runtime.CompilerServices;

namespace BoardHub.Gitea.Internal;

internal static class GiteaPaging
{
    /// <summary>
    /// Streams the elements of all pages of a resource without links to the next page, which are most resources below an issue
    /// or pull request. Pages can be shorter than requested, as instances have their own limit and leave out what the user is not
    /// allowed to see, so only an empty page is certain to be past the end.
    /// </summary>
    public static async IAsyncEnumerable<T> GetNumberedPagesAsync<T>(
        this WebApiClient api, string uri, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var number = 1;
        List<T> page;
        do
        {
            page = await api.GetAsync<List<T>>($"{uri}?page={number++}&limit=50", cancellationToken).ConfigureAwait(false);
            foreach (var item in page)
                yield return item;
        }
        while (page.Count > 0);
    }

    public static async Task<List<T>> GetAllNumberedPagesAsync<T>(this WebApiClient api, string uri, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        await foreach (var item in api.GetNumberedPagesAsync<T>(uri, cancellationToken).ConfigureAwait(false))
            items.Add(item);
        return items;
    }
}
