# One method for all linked items

`GetParentAsync`, `GetChildrenAsync` and `GetRelatedWorkItemsAsync` became `GetLinkedWorkItemsAsync`, which returns every linked item once with flags for how it is linked. Pull requests got the same, with their own flags.

## Issues and solutions

- **Introspecting the GraphQL schema of gitlab.com returns the whole schema.** Even `{ __type(name: "...") { ... } }` answers with all types, about 9 MB per request. Save it to a file once, and look up the types with a script.
- **The GraphQL schema of GitHub can be read without signing in**, at <https://docs.github.com/public/fpt/schema.docs.graphql>, and that of a server at `public/ghes-3.19/schema.docs-enterprise.graphql`. Compare the two: `trackedIssues` and `trackedInIssues` don't exist on a server, and a query with an unknown field fails as a whole.
- **Anonymous GraphQL queries on gitlab.com have a maximum complexity of 200.** Asking for several features of a work item at once exceeds it, so every feature has its own query.
- **Azure DevOps refuses anonymous requests for an organization, also when everything is public**, by redirecting to a sign-in page. The same requests work below a project, so `SharedPath` adds the project when there are no credentials.
- **GitLab only has duplicates, moves, clones and mentions in system notes.** Their texts are in `app/services/system_notes/issuables_service.rb` in its repository. Reopening a duplicate leaves the note, so only closed ones count.
- **GitHub and Gitea return the full items that mention an issue in its timeline**, and its comments as well, so one request serves both directions of a mention.
- **Dependencies in Gitea can be turned off per repository, which gives a 404**, and can be pull requests too.
- **Names of flags have to say which side they are about.** `BlockedBy` is ambiguous as a filter for linked items. `WorkItemRelationships` therefore describes the linked item (`Blocker`), and `PullRequestRelationships` always has the pull request as its subject.
- **Not verified, as there was no GitHub account at hand:** whether `MARKED_AS_DUPLICATE_EVENT` is in the timeline of the original issue. The query checks `duplicateOf` of what it finds, so at worst `Duplicate` is missing.
