# Integration tests against servers in containers

`BoardHub.IntegrationTests` was added, with GitLab as its first server. How to use and extend it is in `AGENTS.md`; this is what mattered while building it.

- **The address must be known before the server starts.** GitLab, Gitea and Forgejo put their configured address in links, and `WebApiClient` refuses to follow links to another origin. A random port that Docker assigns is only known afterwards, so `SelfHostedServer` picks the port itself.
- **A reused container needs a fixed port.** Testcontainers recognizes a container by a hash of its configuration, which includes the port and environment. Disposing it also stops it, so the fixture leaves it alone when reusing.
- **Don't wait for the health check of the GitLab image.** It only runs once a minute. Requesting `/users/sign_in` notices sooner. `/-/readiness` is no alternative, as GitLab only answers it to monitoring addresses.
- **GitLab has no API for the first token.** It is created with `gitlab-rails runner` inside the container. All other seeding uses the API.
- **GitLab processes merge requests in the background.** Whether one can be merged, and its links to issues and commits, are only there after a while. Seeding polls for these, so that tests never have to wait.
- **Timing:** GitLab takes about three minutes from a cold start and 20 seconds when reused, and uses about 3 GB of memory.
- **The base class was tried with other vendors.** Throwaway servers for `gitea/gitea:29.0.0` and `codeberg.org/forgejo/forgejo:17.0.5` started and answered in 30 seconds, with the same class for both: port 3000, `/api/healthz` as ready path, the settings `GITEA__security__INSTALL_LOCK=true` and `GITEA__server__ROOT_URL`, and a token from `su git -c "gitea admin user create --admin ... --access-token --access-token-scopes all"`. Both have been added since, see [2026-12-30-gitea-forgejo.md](2026-12-30-gitea-forgejo.md).
- **Build output is flooded by known warnings.** Filter `Proj0212`, `Proj0213` and `Proj3000` to see new ones.
- **Don't edit files with `sed` on this checkout** without checking line endings: the working copy has CRLF, and a rewritten file can show up as changed entirely.
