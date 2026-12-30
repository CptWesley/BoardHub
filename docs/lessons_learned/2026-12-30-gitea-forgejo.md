# Gitea and Forgejo

`BoardHub.Gitea` and `BoardHub.Forgejo` were added. They started as one package, but each vendor should have its own, with its own options and authentication, and without a dependency on another vendor. The source files in `BoardHub.Gitea/Internal` are therefore compiled into both. Their Swagger documents (`/swagger.v1.json` of an instance) say little about behavior, so everything below comes from trying it on `gitea/gitea:29.0.0` and `codeberg.org/forgejo/forgejo:17.0.5`. The integration tests were also run once with older images: the library works from Gitea 1.22.6 and Forgejo 9.

- **An empty list can be `null`.** The timeline of an issue does this. `WebApiClient` now reads it as an empty list.
- **Not every list has a `Link` header.** Timelines and reviews never do, and dependencies only on Gitea. Pages can also be shorter than requested, as unreadable items are left out after paging. `GiteaPaging` therefore continues until a page is empty.
- **Dependencies that the user can't read are placeholders**, with number 0, the title "HIDDEN" and no repository.
- **Searching for several words differs per version**: Gitea 29 only finds them next to each other. So one word is sent and the others are checked in the response.
- **`commits/{sha}/pull` only knows merge commits.** Listing the commits of a pull request fails on Forgejo with status 500 once the target branch is deleted. `commits?sha={head}&not={merge base}` always works.
- **The source branch of a pull request changes to `refs/pull/1/head`** when it is deleted; `label` keeps the name.
- **Requests for pull requests fail with 404** in a repository without commits, and so do those for anything that is disabled in its settings.
- **Threads:** Gitea 29 can have several on one line and tells them apart with `in_reply_to_id`. Older versions and Forgejo treat all comments on a line as one thread.
- **Only websites can resolve threads on Forgejo**, not its API. `GiteaServer` signs in to the website for it. Gitea 1.24 and Forgejo 11 also need the `_csrf` cookie as a form field there.
- **`mergeable` can't be trusted while seeding.** It is true while Gitea is still checking, after which merging fails with 405, and always false for drafts. So repeat the merge itself.
- **Device flow** exists since Gitea 29, and not on Forgejo.
