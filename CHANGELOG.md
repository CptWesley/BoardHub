# Changelog

Every release of the BoardHub package, newest first. The entry of the latest version is also its `PackageReleaseNotes` in `src/props/package.props`, which nuget.org shows.

## 1.0.0 (unreleased)

- First release: read-only, vendor-agnostic access to the work items, pull requests and discussions of GitHub, GitLab, Gitea, Forgejo and Azure DevOps, including their self-hosted versions.
- `GetLinkedWorkItemsAsync`, `GetPullRequestsAsync` and `GetWorkItemsAsync` tell how work items and pull requests are linked, for example whether one blocks, closes or mentions the other, and can be limited to some of those relationships.
