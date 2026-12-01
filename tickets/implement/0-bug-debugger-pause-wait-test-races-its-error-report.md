description: A user-interface test of the debugger checked that an error had been reported before the background thread had had time to report it, so it failed now and then on a slow machine; the test now waits for the report.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/DebuggerPauseWaitTest.cs
difficulty: easy
repro: static
----
# `AReadThatThrowsDoesNotEndTheWait` asserted the report before it could have happened

## What was wrong

The case made the next read of the debugger's own row throw, waited until the stand-in's count of failed reads reached one, and then at once asserted that exactly one error had been reported. Those are two separate steps on the debugger's wait thread, not one:

- `Debugger.PauseWaitLoop` (`src/windows/Dataphoria/Debug/Debugger.cs`, around line 300) calls `dataphoria.Invoke(...)`. The stand-in's `Record` increments the failed-read count and *then* throws, so the count the test waits on is published while the exception is still unwinding.
- The exception leaves that `Invoke`, is caught in the loop, and only then does `ReportPauseWaitError` marshal through a *second* `Invoke` to append the error to the errors pane, which is what the test's reported-error count counts.

So the test thread could see one failed read with zero reported errors - expected 1, but was 0 - which is exactly how CI failed. Nothing is wrong with the product code: a wait that genuinely never reported would fail every run, and this passed every run for the whole commit range before and after the one red run.

## The change, already applied

The change is in the working tree, made during the fix stage and carried by its commit. In `AReadThatThrowsDoesNotEndTheWait`, before the `Is.EqualTo(1)` assertion:

```csharp
WaitUntil(() => _dataphoria.ReportedErrors() >= 1, "the failed read was never reported");
Assert.That(_dataphoria.ReportedErrors(), Is.EqualTo(1), "the failed read was not reported exactly once");
```

The `Is.EqualTo(1)` is kept rather than relaxed to the wait alone: a wait that reported once per interval instead of once per failure is the thing that assertion exists to catch, and the pause the case goes on to request is several intervals further on, so the second reported-error assertion at the end of the case still catches it too. A comment at the site records why the wait is there. No product code was touched.

## What was already checked

- The other three cases in the fixture do not have this shape. `StartingTheDebuggerIssuesNoWaitForPause` asserts an absence; `StoppingAndDisposingEndTheOneWait` waits on the read list and asserts on the read list, and `Stop` sets `IsWaitingForPause` on the calling thread; `ThePauseWaitReportsOnePauseOnce` waits on its own report counter, and `_isPaused` is assigned before the property notification that increments it, on the same thread.
- The other threaded fixtures that poll - `AbandonedClientProcessTest`, `AbandonedSessionCleanupTest`, `ConnectionKeepAliveTest`, `DebuggerSessionTest`, `NativeSessionCleanupTest`, `NativeSessionKeepAliveTest`, `WindowsClientSmokeTest` - each wait on the very thing they then assert, so the shape is confined to the one site.
- `dotnet build Dataphor.slnx` is clean, and the fixture passed 20 consecutive runs in Debug.

## TODO

- Re-run the fixture before anything else, because the change arrives already applied in the tree rather than as work to do: `dotnet test tests/UI.Tests --no-build --filter 'FullyQualifiedName~DebuggerPauseWaitTest'` after `dotnet build Dataphor.slnx`. Loop it a few times in Debug and confirm every run is green.
- Confirm the file kept its UTF-8 byte-order mark and CRLF line endings (`file tests/UI.Tests/DebuggerPauseWaitTest.cs`), since only that one file changed.
- Hand off to review naming the filter used and the number of loop iterations run.
