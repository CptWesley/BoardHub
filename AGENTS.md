# AGENTS.md

This file provides guidance to coding agents when working with code in this repository. `CLAUDE.md` only imports it, so make changes here.

BoardHub is a .NET library that gives vendor-agnostic, read-only access to the work items, pull requests and discussions of GitHub, GitLab, Gitea, Forgejo and Azure DevOps. It is one project and one package, `src/BoardHub`, with a folder and namespace per vendor.

## Communication Style

Respond terse like smart caveman. All technical substance stay. Only fluff die.

Rules:
- Drop: articles (a/an/the), filler (just/really/basically), pleasantries, hedging
- Fragments OK. Short synonyms. Technical terms exact. Code unchanged.
- Pattern: [thing] [action] [reason]. [next step].
- Not: "Sure! I'd be happy to help you with that."
- Yes: "Bug in auth middleware. Fix:"

Switch level: /caveman lite|full|ultra|wenyan
Stop: "stop caveman" or "normal mode"

Auto-Clarity: drop caveman for security warnings, irreversible actions, user confused. Resume after.

Boundaries: code/commits/PRs written normal.

## Code Navigation

Activate the current dir as project using Serena.

Prefer Roslynaut, LSP or Serena over bash commands, grep and glob when navigating or editing the C# code base. Roslynaut sees the code as the compiler does: use `document_symbols`, `symbol_source`, `find_symbols`, `workspace_symbols`, `references` and `callers` instead of reading and grepping `.cs` files, and `diagnostics` instead of building after an edit. Pass projectPath `src/BoardHub.slnx` (absolute path) and keep passing the same path so the loaded workspace is reused.

## Lessons Learned Previous Sessions

Check [docs/lessons_learned/INDEX.md](docs/lessons_learned/INDEX.md) for a similar prior task before starting new work — one line per entry, links to the full write-up.

After each session, create a "lessons learned" markdown file in `docs/lessons_learned/`, named `YYYY-MM-DD-short-topic.md`. It should give a clear summary of issues you (the AI) ran into and how we solved them, so a next session doesn't run into them again. Add a reference to the file with a single, short sentence summary to `docs/lessons_learned/INDEX.md`.

## Commands

Requires the .NET 11 SDK. Run from the repository root:

```sh
dotnet build src/BoardHub.slnx
dotnet test src/BoardHub.slnx                      # every target framework, including net48, and the integration tests
dotnet test src/BoardHub.slnx --filter "FullyQualifiedName!~IntegrationTests"      # without Docker
dotnet test src/BoardHub.slnx -p:CollectCoverage=false --filter "FullyQualifiedName~IntegrationTests"
dotnet test src/BoardHub.slnx -f net11.0 -p:CollectCoverage=false --filter "FullyQualifiedName~GitLabTests.Workspace_CanBeInSubgroups"
dotnet pack src/BoardHub.slnx -c Release -o <directory>
```

- **Build the solution, not a single project.** The analyzer configuration is found through `$(SolutionDir)`, which is undefined when building a `.csproj`; that build ignores `src/analyzers-config.ini` and reports hundreds of irrelevant StyleCop warnings.
- There is no separate lint step: analyzers run during the build. The only expected warnings are `Proj0212` and `Proj0213` (missing package icon) and `Proj3000` (BOM in `.net.csproj`). Use `--no-incremental` to see the warnings of projects that are already up to date.
- Packing validates that the API is the same on all target frameworks, and rewrites the tracked `CompatibilitySuppressions.xml` when the public API has changed. Review that diff instead of editing the file by hand.
- Tests write coverage to `/testresults` at the root of the drive, unless `CollectCoverage` is false.

## Versions and Release Notes

`CHANGELOG.md` holds every version's notes, newest first, and the top entry is also the `PackageReleaseNotes` in `src/props/package.props`, word for word (in a CDATA block there). Name the vendor when a change affects only one. A change users notice (an API, an option, a fix, a README section) gets a line in both, written as the existing ones are: what it does now, and what it did before for a fix. Refactorings, tests and CI changes get none.

- Before adding a note, check whether the `<Version>` in `package.props` is already published: `curl -s https://api.nuget.org/v3-flatcontainer/boardhub/index.json` lists nuget.org's versions (a 404 means none are), and `git tag -l v<version>` shows whether it was tagged. A tag counts as released even when nuget.org lacks the version.
- If it is unpublished, add the note to its entry, marked `(unreleased)`, and leave the version as it is.
- If it is published, bump it yourself: the patch for fixes only, the minor for new features or changed behavior, the major for breaking changes. Start a new `(unreleased)` entry at the top of `CHANGELOG.md`, and replace `PackageReleaseNotes` with it, so `package.props` only carries the new version's notes.
- On release, replace `(unreleased)` with the date of the tag.

## CI and Publishing

`.github/workflows/ci.yml` tests every target framework on Windows, and the latest one with the integration tests on Ubuntu. It fails when packing changes `CompatibilitySuppressions.xml`, so commit that file along with the API change. The warning `Proj6013` only shows there, as lock files are only enabled on CI.

A tag `v1.2.3` packs version 1.2.3 and pushes it to nuget.org through trusted publishing: the repository secret `NUGET_USER` holds the nuget.org profile name, and nuget.org needs a trusted publishing policy for the workflow file `ci.yml`. It also pushes the package to GitHub Packages, and creates the tag's GitHub release with the package attached, as a prerelease for a tag such as `v1.2.3-beta`. The build provenance attestation requires the repository to be public. The version comes from the tag but the release notes from `package.props`, so make sure they match before tagging.

## Architecture

`Core` has the public interfaces, plus the shared implementation in `Core/Internal`. The vendor folders (`GitHub`, `GitLab`, `Gitea`, `Forgejo`, `AzureDevOps`) only use `Core`, never each other, apart from Forgejo as described below. The compiler does not guard that. Each has the same shape:

- `*Platform`: the public entry point. Its internal constructor takes a `Func<HttpClient>`, which is how tests replace the network.
- `*PlatformOptions`, `I*Authentication` and its PAT and device flow implementations: the rest of the public API.
- `*Workspace`, `*WorkItem`, `*PullRequest`: internal classes that wrap a DTO from `Dtos.cs` and send further requests when navigated.

All vendor requests go through `Core/Internal/WebApiClient`, apart from those for signing in (`DeviceFlow`). It handles caching, paging through `Link` headers, redirects, the refusal to send credentials to another origin, and turning failures into `PlatformException`. Consequences:

- `FindAsync` returns null for 404 and 410; `GetAsync` throws.
- `PostAsync` is for queries only. Responses can come from the cache, so never post anything that changes data.
- GraphQL and some searches report failures or incomplete results with status 200. Pass `isCacheable` so that these are not cached.
- `IsAnonymous` tells whether there are credentials. Skip requests for links that the vendor refuses without them.
- Connections come from `SharedHttpClientFactory`. Create a client per request and never store one, or DNS changes are missed on .NET Standard.

Links between items are flags, as items can be linked in several ways. `LinkCollector` combines what several requests return about the same item, ignores what the filter leaves out, and requests items of which only the address is known. Ask it with `Wants` before sending a request. Azure DevOps doesn't use it, as it can request all linked items at once. No vendor lists what an item mentions, so every vendor has a `*Links` class that finds references in texts.

Where the vendors differ:

- **GitHub** uses REST. `GitHubLinks` uses GraphQL for links that REST lacks: closing pull requests, duplicates, task lists and, on Enterprise Server, parents and children. REST lists pull requests as issues too, so these have to be filtered out.
- **GitLab** uses GraphQL for work items and REST for everything else; `GitLabClient` combines the two. Epics belong to groups, so a work item's `WorkspacePath` is not always a workspace that can be opened. Mentions, duplicates, moves and clones only show in system notes, whose texts `GitLabLinks` recognizes.
- **Gitea** and **Forgejo** have their own, independent public types. Everything else is in `Gitea/Internal`, which both use, so never use the public types of either vendor there. Their APIs differ slightly, so recognize that by what a response contains, not by the platform. Most lists below an issue or pull request have no `Link` header; read those with `GiteaPaging`. Only the timeline of an issue tells which pull requests close it, so `GiteaLinks` finds the opposite direction in texts.
- **Azure DevOps** shares `AzureDevOpsOrganization` between the items of an organization. Anonymous requests must be for a single project, see `SharedPath`. It caches work item types, which are needed to map customizable state names to `WorkItemState`. Work items belong to the project, even when the workspace is a single repository.

The README documents the vendor-specific behavior users see, including a table that maps concepts between vendors. Update it when that behavior changes.

## Conventions

- The package targets `netstandard2.0` and `net5.0` through `net11.0` with C# 15, so newer syntax is fine but newer APIs often are not. Put replacements for missing members in `Core/Internal/Polyfills.cs`.
- Get the time from the `TimeProvider` of the platform, never from the system clock.
- Methods that return `IAsyncEnumerable` and validate arguments are not iterators themselves; they validate, then call a private iterator, so that invalid arguments throw right away instead of when enumerating. Use the `Parsing` helpers for validation.
- Use `ConfigureAwait(false)` on every await in the library.
- Package versions live in `src/Directory.Packages.props`. The versions in the group "Dependencies of the package" are deliberately the lowest that work, as consumers can't use older ones; don't update them routinely.
- Shared project settings live in `src/props`: `package.props` for the library, `xunit.props` for tests.

## Tests

Tests run a real platform against `StubServer`, which has a queue of responses per `"METHOD /path?query"`, records what was sent, and fails the test on any request that was not queued.

.NET 5 to 7 use xunit v2 and the other frameworks xunit v3, so tests must compile with both. `TestContext.cs` stands in for the v3 class on the older frameworks.

### Integration tests

`BoardHub.IntegrationTests` runs the platforms against real servers in containers, through Testcontainers, so it needs Docker with Linux containers. It only uses the public API, and only runs on the latest framework.

- `SelfHostedServer` is the fixture that starts a container and has the helpers to fill it. `Scenario` describes what every server is filled with, and `SelfHostedTests` has the tests that every vendor must pass on it.
- To add a vendor, derive a server that gives the image, its settings and `SeedAsync`, and a test class with only what is specific to the vendor. Vendors with the same API can share a server class and differ in the image, as `ForgejoServer` does with `GiteaServer`. Set the address of the server (`BaseAddress`) in its settings, as it ends up in links and the platforms refuse to follow those to another origin.
- Images are pinned to an exact version, so Docker downloads them once and keeps them. Update the tag in the server class.
- Set `BOARDHUB_REUSE_CONTAINERS=true` to keep the container running between runs, which skips starting GitLab. Each run creates its own workspace in it. Remove it with `docker rm -f -v boardhub-gitlab boardhub-gitea boardhub-forgejo` when done, and after changing its image or settings, as the old one still occupies the name and port.
