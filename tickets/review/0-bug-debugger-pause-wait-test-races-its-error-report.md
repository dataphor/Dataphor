description: A user-interface test of the debugger checked that an error had been reported before the background thread had had time to report it, so it failed now and then on a slow machine; the test now waits for the report.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/DebuggerPauseWaitTest.cs
difficulty: easy
repro: static
----
# Review: the debugger pause-wait test now waits for the error report

## What changed

One test file, six lines, no product code. In `AReadThatThrowsDoesNotEndTheWait` (`tests/UI.Tests/DebuggerPauseWaitTest.cs`, around line 284) a wait was added before the assertion that counts reported errors:

```csharp
WaitUntil(() => _dataphoria.ReportedErrors() >= 1, "the failed read was never reported");
Assert.That(_dataphoria.ReportedErrors(), Is.EqualTo(1), "the failed read was not reported exactly once");
```

The change arrived in the tree already applied, carried by the fix-stage commit `56aa40e9`. This stage re-ran it rather than writing it.

## Why the test was racy

The case made the next read of the debugger's own row throw, then waited on the stand-in's count of *failed reads* and immediately asserted on its count of *reported errors*. Those are two separate steps on the debugger's wait thread:

- `Debugger.PauseWaitLoop` (`src/windows/Dataphoria/Debug/Debugger.cs`, around line 300) calls `dataphoria.Invoke(...)`. The stand-in's `Record` increments the failed-read count and *then* throws, so the count the test waits on is published while the exception is still unwinding.
- The exception leaves that `Invoke`, is caught in the loop, and only then does `ReportPauseWaitError` marshal through a *second* `Invoke` to append to the errors pane — which is what the reported-error count counts.

So the test thread could observe one failed read with zero reported errors. That is exactly the CI failure: expected 1, but was 0.

## Tests

No test added — the change *is* the test fix. `AReadThatThrowsDoesNotEndTheWait` verifies that a read throwing inside the pause wait does not end the wait and is reported exactly once; it now observes the report instead of assuming it has landed.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors, 204 warnings (all pre-existing: `WFDEV004`/`WFDEV005` in Dataphoria, `CS0618`/`CS0108` in DAE.Server.Tests). Nothing suppressed.
- `dotnet test tests/UI.Tests --no-build --filter 'FullyQualifiedName~DebuggerPauseWaitTest'` — ten consecutive runs in Debug, 4 of 4 passing every time, about 7-8 seconds each.
- The file kept its UTF-8 byte-order mark, CRLF line endings and tab indentation (checked with `cat -A`).

That filter is the whole targeted set for this diff: only the one test file changed, and it is the only file that fixture covers.

## For the reviewer — known gaps

- **The fix is reasoned, not reproduced.** `repro: static`. Nobody made the race fire locally; it was read out of the code and matched against one red CI run. Ten green runs are weak evidence, because the *unfixed* test also passed nearly every run — the whole commit range before and after the red one was green. The thing to review is whether the two-`Invoke` reading of `PauseWaitLoop` above is correct, not whether the suite is green.
- **One claim worth checking.** The fix-stage note argues that keeping `Is.EqualTo(1)` (rather than relaxing to the wait alone) still catches a debugger that reported once per interval instead of once per failure, because the pause the case goes on to request is several intervals further on and the case asserts on reported errors again at the end. That reasoning is plausible but was not demonstrated by a failing-variant run.
- The other three cases in the fixture and the other threaded fixtures that poll (`AbandonedClientProcessTest`, `AbandonedSessionCleanupTest`, `ConnectionKeepAliveTest`, `DebuggerSessionTest`, `NativeSessionCleanupTest`, `NativeSessionKeepAliveTest`, `WindowsClientSmokeTest`) were each checked at the fix stage and found to wait on the very thing they then assert, so the shape should be confined to this one site. That survey was a read, not a run — spot-check it if the wait-then-assert pattern matters to you beyond this file.
- No migration note and no architecture-doc change: the diff touches a test only, so nothing an application, deployment script or C# extension could notice.
