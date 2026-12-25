namespace BoardHub.GitLab;

/// <summary>Addresses of a GitLab instance, which can be self-managed and live below a path of its host.</summary>
internal static class GitLabAddress
{
    private static readonly Uri Default = new("https://gitlab.com/");

    /// <summary>Checks the address of an instance and makes it end with a slash, so that others can be resolved against it.</summary>
    public static Uri Normalize(Uri? address, string parameterName)
    {
        if (address is null)
            return Default;

        return address.IsAbsoluteUri && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
            ? new Uri(address.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/")
            : throw new ArgumentException($"'{address}' is not an absolute HTTP address.", parameterName);
    }

    /// <summary>
    /// Gets the path of the project or group from the address of an item in it, such as
    /// "https://gitlab.com/group/project/-/issues/1" or "https://gitlab.com/groups/group/-/work_items/1".
    /// </summary>
    /// <param name="itemUrl">The address of the item.</param>
    /// <param name="root">The normalized address of the instance.</param>
    public static string GetWorkspacePath(Uri itemUrl, Uri root)
    {
        const string groups = "groups/";
        var path = itemUrl.AbsolutePath;
        path = path.StartsWith(root.AbsolutePath, StringComparison.Ordinal) ? path.Substring(root.AbsolutePath.Length) : path.TrimStart('/');

        var end = path.IndexOf("/-/", StringComparison.Ordinal);
        if (end >= 0)
            path = path.Substring(0, end);

        // No group can have this name, so it can't be part of the path of a project.
        return path.StartsWith(groups, StringComparison.Ordinal) ? path.Substring(groups.Length) : path;
    }
}
