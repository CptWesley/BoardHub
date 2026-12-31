# Release workflow

`.github/workflows/ci.yml` was added, based on that of Roslynaut. What it does and needs is in `AGENTS.md`; this is what mattered while building it.

- **Rehearse CI locally in a clean clone with `GITHUB_ACTIONS=true`.** `common.props` then enables lock files and locked restores. No lock files are committed, and restoring works without them; it writes `packages.lock.json` files, so don't do this in the working copy. For Linux, run the same in the container `mcr.microsoft.com/dotnet/sdk:11.0`.
- **Tests must not collect coverage on CI.** It goes to `/testresults` at the root of the drive, which the user of a Linux runner can't create. Pass `-p:CollectCoverage=false`.
- **The frameworks are split over the runners.** .NET Framework only runs on Windows, and .NET 5 needs an OpenSSL version that current Ubuntu lacks, so Windows tests every framework. Its runner has no Linux containers, so the integration tests run on Ubuntu, with only the latest framework.
- **Package validation never fails by itself**, as `ApiCompatGenerateSuppressionFile` accepts every difference. The workflow therefore checks with `git diff` that packing left the file as it was. It is the same when packed on Linux.
- **GitHub Packages takes no symbols**, so push there with `--no-symbols`. Pushing to nuget.org includes the `.snupkg`.
- **Attestations need a public repository**, unless the owner has GitHub Enterprise Cloud. The step comes before the pushes, so a release from a private repository fails without publishing anything.
