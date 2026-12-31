# GitLab stores the same closing link twice

All `GitLabTests` of the integration tests failed on the Linux CI runner with `The server did not finish processing`, while earlier runs passed. The last response listed two `closingMergeRequests`, and `GitLabServer.SeedAsync` waited for exactly one.

- **Cause:** a race in GitLab (seen in 19.7.0). The background jobs for a push and for a new merge request both call `persist_merge_request_issues!`, which deletes the links and inserts them again. When the two overlap, both insert the link. The unique index leaves out links of the type `closes`, so both rows stay, and waiting longer doesn't help.
- **Fix:** seeding waits for at least one link. The library was right already, as `LinkCollector` combines links to the same item.
- **When waiting for a server, wait for "at least", not for an exact number**, unless the server guarantees that there are no duplicates.
- **Checking what GitLab does:** its source is in the image, so there is no need to guess: `docker run --rm --entrypoint bash gitlab/gitlab-ce:<tag> -c 'cd /opt/gitlab/embedded/service/gitlab-rails && grep -rn ... app'`. Set `MSYS_NO_PATHCONV=1` in Git Bash. The database can be queried and changed with `gitlab-psql -c` through `Container.ExecAsync`, which is how the duplicate was forced to check the tests.
- **The Windows CI job says nothing about these tests**, as it filters them out.
