# Flaky tests on .NET Framework

`GitLabTests.LinkedWorkItems_ComeFromNotes` failed on the Windows CI runner, with the response of one item given to the request for another. The library was right; `StubServer` was not.

- **Cause:** all GraphQL requests have the same key (`POST /api/graphql`), so parallel ones get their responses in order of arrival. `StubServer` read the body before it took a response from the queue. On .NET Framework that read continues on another thread, so the order was random. Newer frameworks complete it synchronously.
- **Fix:** `StubServer.SendAsync` records the request and takes its response before its first `await`, and adds the body to the record afterwards. Keep it that way.
- **Reproducing:** 15 runs on an idle machine with many cores all passed. Eight processes of `src/BoardHub.Tests/bin/Debug/net48/BoardHub.Tests.exe -class BoardHub.Tests.GitLabTests` at once, each with `ProcessorAffinity = 3` (two cores), failed 58 of 64 times before the fix, and 0 of 72 after it. Do this for any test that only fails on CI.
