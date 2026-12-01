description: A user-interface test of the debugger checked that an error had been reported before the background thread had had time to report it, so it failed now and then on a slow machine; the test now waits for the report.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/DebuggerPauseWaitTest.cs
----
# Complete: the debugger pause-wait test now waits for the error report

## What landed

One test file, no product code. In `AReadThatThrowsDoesNotEndTheWait` (`tests/UI.Tests/DebuggerPauseWaitTest.cs`), the assertion that counts errors appended to the Errors pane is now preceded by a wait for the first one:

```csharp
WaitUntil(() => _dataphoria.ReportedErrors() >= 1, "the failed read was never reported");
Assert.That(_dataphoria.ReportedErrors(), Is.EqualTo(1), "the failed read was not reported exactly once");
```

The edit itself arrived with `ticket(fix): bug-debugger-pause-wait-test-races-its-error-report`; the implement stage re-ran it, and this stage reviewed it and tightened the comment that explains it.

## Why the test was racy, confirmed

The case makes the next read of the debugger's own row throw, waits on the stand-in's count of *failed reads*, and then asserts on its count of *reported errors*. Those are two separate steps on the debugger's wait thread, and the lock handoff between them is what opens the window:

- `StandInDataphoria.Invoke` holds `_syncHandle` while it runs the delegate. `Record` increments `_failedReads` and *then* throws, so the count becomes readable only once the exception has left `Invoke` and released the lock.
- `Debugger.PauseWaitLoop` (`src/windows/Dataphoria/Debug/Debugger.cs`, around line 300) catches that exception and calls `ReportPauseWaitError`, which marshals through a **second** `Invoke` — so it must retake the same lock the test thread has just been let into.

At the instant the test thread can first see one failed read, the wait thread is in the catch block with the report still ahead of it, and the two threads then race for `_syncHandle`. If the test thread wins, `ReportedErrors()` is 0. That is exactly the CI failure (expected 1, but was 0). The fix-stage note called this reasoning "plausible"; reading the lock handoff makes it certain, not merely plausible — no instrumentation was needed and none would have added anything.

## Review findings

**Checked by reading:** the fix-stage diff first and on its own; the whole of `DebuggerPauseWaitTest.cs` (587 lines) including the `StandInDataphoria` lock discipline and the `_reportedErrors` / `_failedReads` publication; `PauseWaitLoop`, `ReportPauseWaitError` and `CheckForPause` in `src/windows/Dataphoria/Debug/Debugger.cs`; the `errorReported` latch that makes "exactly one" reachable at all.

**Checked by running:** `dotnet build Dataphor.slnx` (0 errors, 204 warnings, all pre-existing `WFDEV004`/`WFDEV005` in Dataphoria and `CS0618`/`CS0108` in DAE.Server.Tests; nothing suppressed), then `dotnet test tests/UI.Tests --no-build --filter 'FullyQualifiedName~DebuggerPauseWaitTest'` five times before the comment edit and three times after — 4 of 4 passing every run, 7-8 seconds each. One ring wider: `AttachedDataViewTest`, `DesignerRegistrationTest` and `ScriptCompilerTest` together, 21 of 21 passing in 4 seconds. That ring is deliberately narrow and that is the whole of it: the diff is one test file with no product code, so there is no path by which another fixture could regress. CI runs the full suite.

**Fixed in this pass (minor):** the comment at the wait site attributed its own reasoning to the wrong assertion. It defended keeping `Is.EqualTo(1)` on the grounds that "the pause below is several intervals further on, so a report per interval is still caught here" — but *here* is the assertion a few microseconds after the first report, which cannot see a second interval; the per-interval case is caught by the identical assertion at the **end** of the case. The comment now says what each of the two lines is for, and names the lock retake as the thing that widens the window. No behaviour change; the file kept its UTF-8 byte-order mark, CRLF line endings and tab indentation (verified with `xxd`, which `sed`/`cat -A` had masked by stripping the carriage returns).

**Noticed and deliberately left in place:** `Assert.That(debugger.IsWaitingForPause, Is.True, "a read that threw ended the wait")`, two lines above the change, is observed while the wait thread is still unwinding the throw — `_pauseWaitThread` is cleared only in the loop's `finally`, so that assertion cannot by itself prove the wait survived. It is not a flake (it can only pass spuriously, never fail spuriously), and the behaviour is genuinely carried by the later `debugger.Pause()` / `WaitUntil(() => debugger.IsPaused)` pair in the same case, which a wait that had ended would fail. Left uncommented because a remark at every assertion whose weight is carried further down the case would be noise, not knowledge.

**No tickets filed, and no tripwires recorded.** Nothing met the filing bar: the one defect found was the misattributed comment, fixed in place, and there is no conditional concern to park — the race the ticket names is now closed rather than deferred, and the latch that makes "exactly one" true is in product code that this ticket did not touch and found correct.

**Tests:** none added. The change *is* the test fix, and the case it fixes already pins the behaviour — a read that throws inside the pause wait does not end the wait and is reported exactly once. No test was cut: the fixture's four cases each pin a distinct part of the wait's contract (no `WaitForPause` call issued, one pause reported once, one wait thread across a restart, a throwing read survived and reported), and none restates the implementation or verifies a mock.

**Survey of the same shape elsewhere, spot-checked as a run rather than taken on trust:** the fix stage claimed the wait-then-assert-on-a-different-counter shape was confined to this one site. Re-checked by grep across `tests/UI.Tests` and the threaded fixtures in `tests/DAE.Server.Tests` (`AbandonedClientProcessTest`, `AbandonedSessionCleanupTest`, `ConnectionKeepAliveTest`, `DebuggerSessionTest`, `NativeSessionKeepAliveTest`): the UI fixtures' only polling helpers are `WindowsClientProcess`'s UI-Automation waits, which return the element they waited for; the server fixtures poll inline with their own deadlines, and `DebuggerSessionTest`'s single `WaitUntil` call site asserts the very predicate it waited on. The claim holds.

**Docs:** none owed, and that was checked rather than assumed. The diff touches a test file only — nothing an application, a deployment script or a C# extension could notice — so no `docs/migration-notes.md` entry and no page under `docs/architecture/`. The behaviour the test characterizes is unchanged.
