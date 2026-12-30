# One package instead of six

`BoardHub.Core` and the five vendor packages became one project and one package, `BoardHub`, before the first release. Namespaces stayed the same. The empty placeholder application that used the name `BoardHub` was removed.

- **Why one package:** the vendors use internals of the core, but NuGet only guarantees a minimum version of a dependency. Mixing versions, such as GitHub 1.0 with GitLab 1.1, could therefore fail at runtime with a `MissingMethodException`, which package validation doesn't detect. No vendor has dependencies of its own, so separate packages saved nothing in return.
- **When to split again:** only when a vendor needs a heavy dependency.
- **Forgejo no longer compiles the source files of Gitea**, so the tests don't need an `extern alias` anymore.
- **Nothing but review keeps the vendors apart now.** They used to be separate assemblies; see the architecture section of `AGENTS.md` for what may use what.
- **Checking a move like this:** the targets in the new `CompatibilitySuppressions.xml`, which packing writes, should be those of the old files combined. Pack the old commit first, as its tracked files can be stale: that of GitHub lacked one entry.
