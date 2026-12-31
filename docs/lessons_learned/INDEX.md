# Lessons Learned Previous Sessions

Index of past-session lessons, referenced from the **Lessons Learned Previous Sessions** section of [../../AGENTS.md](../../AGENTS.md). One line per entry — check here for a similar prior task before starting new work, then open the linked file for the full write-up.

Verify any file/type/command still exists before relying on an entry.

<!-- Entry format: - [YYYY-MM-DD-short-topic.md](YYYY-MM-DD-short-topic.md): one short sentence. -->
- [2026-12-30-gitea-forgejo.md](2026-12-30-gitea-forgejo.md): where the APIs of Gitea and Forgejo deviate from their documentation and each other, and what that broke.
- [2026-12-30-integration-tests-containers.md](2026-12-30-integration-tests-containers.md): running platforms against GitLab in a container, and what Gitea and Forgejo need.
- [2026-12-30-single-package.md](2026-12-30-single-package.md): why the six packages became one, and how to check that the public API stayed the same.
- [2026-12-30-linked-items.md](2026-12-30-linked-items.md): what every vendor tells about how items are linked, where that is hidden, and what works without authentication.
- [2026-12-31-release-workflow.md](2026-12-31-release-workflow.md): how the CI and release workflow is set up, and how to rehearse it locally.
- [2026-12-31-flaky-net48-tests.md](2026-12-31-flaky-net48-tests.md): why parallel requests got each other's responses from `StubServer` on .NET Framework, and how to reproduce failures that only CI has.
- [2026-12-31-lock-type.md](2026-12-31-lock-type.md): how locks use `System.Threading.Lock` on .NET 9 and later without conditions at every field.
- [2026-12-31-gitlab-duplicate-links.md](2026-12-31-gitlab-duplicate-links.md): why seeding GitLab sometimes timed out on a link that was stored twice, and how to look into the source and database of GitLab.
