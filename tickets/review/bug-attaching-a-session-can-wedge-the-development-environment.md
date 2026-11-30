description: Review the change that stops the development environment from holding open a request the server can never answer while it waits for the debugger to stop a program.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Debug/Debugger.cs, src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/engine/Server.Hosting/DataphorServiceHostBinding.cs, tests/UI.Tests/DebuggerPauseWaitTest.cs, tests/UI.Tests/UI.Tests.csproj, docs/contributing/running-the-samples.md, docs/migration-notes.md
repro: verified
difficulty: medium
----
# What landed

The development environment no longer issues `.System.Debug.WaitForPause()`. That call is answered only once the debugger reports itself paused - which, between a start and the first stop, is never - and the environment used to leave one outstanding for the whole of a debugging session, on a connection whose send and receive time-outs are both `TimeSpan.MaxValue`. It is replaced by one long-lived thread that reads the debugger's own row every 500 ms and reports the rising edge of `IsPaused`.

Nothing in the engine changed. `Debug.WaitForPause()` the D4 operator is untouched, and the coverage scripts that use it still pass.

## The five pieces

**One wait thread, polled, owned by `Debugger`** (`src/windows/Dataphoria/Debug/Debugger.cs`). `DebuggerThread` and the `new Thread(...)` per unpause are gone. `StartPauseWait` is idempotent and is called from `InternalUnpause`, so a start, a run and every step reuse the one thread instead of adding one each; `StopPauseWait` is called from `InternalClearState`, which `Stop()`, `Dispose()` and the disconnect handler all go through. The thread's own stop condition is the field `_pauseWaitThread` still referring to it, so there is no handle to dispose and nothing for the stopping thread to wait on - it is never joined, because it can be blocked marshalling to the very thread that stops it.

**The read happens on the user-interface thread, not on the wait thread.** This is the one place the implementation deliberately differs from the ticket's wording ("polling ... every 500 ms and marshalling `DebuggerPaused()` to the user-interface thread"): the wait thread is a timer, and it marshals the *read as well as* the callback. The reason is that every query `IDataphoria` answers goes through the one utility process the user-interface thread is already using, and nothing says an `IServerProcess` may be called from two threads at once - the thread this replaces started a server process of its own for exactly that reason, and dropping the `DataSession.ServerSession` dependency means the poll has no process of its own to use. **This is the judgement call most worth a reviewer's attention.** It costs the user-interface thread one row read twice a second while the debugger is started.

**`IDataphoria.DataSession` is no longer reached from `Debugger`.** The interface member stays: `src/windows/Dataphoria/TextEditor/D4Editor.cs` still uses it in four places (script execution and the connection it opens for the analyzer), so this was not its last use.

**Two accepted-tradeoff `NOTE:`s about the infinite time-outs**, at `DataphorServiceUtility.DefaultBuildBinding` and at its host twin `DataphorServiceHostBinding.Build`. Both say the same thing: a D4 script may legitimately run for hours, so a time-out short enough to cut off a wedged call would also cut off correct work; what made the infinite time-out dangerous was a call that by construction could never be answered, and this ticket removed the only one. Revisit condition: another such call, not merely a slow one.

**Documentation.** `docs/migration-notes.md` gains one row under *Custom C# extensions* for the removal of the public `Debugger.DebuggerThread()` and the two new public members (`IsWaitingForPause`, `PauseWaitIntervalMilliseconds`). `docs/contributing/running-the-samples.md` gains the capture instruction the ticket asked for (take a dump, not a sampled report) and has its debugger section brought up to date with the by-hand pass below.

## What was measured

**The three new cases in `tests/UI.Tests/DebuggerPauseWaitTest.cs`** (`dotnet test tests/UI.Tests/UI.Tests.csproj --filter "FullyQualifiedName~DebuggerPauseWaitTest"`, about 5 s, run five times, green every time):

- `StartingTheDebuggerIssuesNoWaitForPause` - starting the debugger and letting the wait run for several intervals issues no call naming `WaitForPause`, and `IsWaitingForPause` is true.
- `ThePauseWaitReportsOnePauseOnce` - a real engine pause is reported through `PropertyChanged("IsPaused")` exactly once, not once per read.
- `StoppingAndDisposingEndTheOneWait` - `Stop()` clears `IsWaitingForPause`; restarting inside the interval the stopped thread is still sleeping out leaves one thread reading, not two; `Dispose()` clears it again.

**Existing tests, all green** (`dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~DebuggerSessionTest|FullyQualifiedName~CoreWcfProtocolTest|Name=DebugBreakpoints|Name=DebugStepping|Name=DebugLibrary"`, 25 cases, 48 s). `DebugTest` was also run and is the recorded known failure `test-pre-3-1-scripts-policy`, unchanged. `dotnet build Dataphor.slnx` is clean, and `tests/UI.Tests` compiles with 0 warnings.

**The by-hand pass, 2026-11-30**, two environments against one out-of-process `DAEServer.exe`, following *Running the development environment*, driven through UI Automation:

- **Attach returned in 131 ms**, ticked `IsAttached` on the session row, swapped the Attach and Detach buttons, and left the window answering. The wedge did not occur.
- **Pause and Run five times, Detach and Attach three times.** Every pause was noticed within the 500 ms interval - the Debug tool strip switched to its paused set (Run, Step Into, Step Over enabled; Pause disabled) and back each time - and **the process's operating-system thread count was 22 before the series and 22 after**, where the thread this replaces would have left one parked per unpause.
- **The two things the previous pass never reached both work.** *Stop Debugging* reverted the whole tool strip and freed the session, re-attaching restarted the debugger, and **closing the environment while paused with a client held exited it in 1.0 s**, leaving the second environment connected and usable.
- The machine was left as found: instance and alias directories redirected into a copy of the layout outside the repository, the copy emptied afterwards, `%ProgramData%\Alphora\Dataphor` untouched (its newest file is from 2022), and `git status` clean but for this ticket's own files. The one file a run always writes, `%APPDATA%\Alphora\Dataphor\4.0\Dataphoria.config`, was written as the page says it will be.

## Known gaps, honestly

- **The wedge itself was never reproduced**, before or after. What this change removes is a design defect the three captured stacks had in common, not a proved cause. If it recurs, the capture instruction now in the page is what would settle it.
- **`StartingTheDebuggerIssuesNoWaitForPause` does not fail against the old code**, because the old `DebuggerThread` reached the server through `IDataphoria.DataSession`, which the stand-in refuses. It pins the invariant going forward rather than reproducing the defect; the ticket said as much, and the by-hand thread count is the measurement that actually distinguishes old from new.
- **The restart case asserts the steady state, not every read.** The outgoing thread can get one last read in - it may already be blocked marshalling when `Stop()` runs - so the case waits for the restart to settle before counting threads. That stale read is harmless (the thread ends at its next look at its own identity) but it is a behaviour a reviewer should agree with rather than discover.
- **Break on exception is still not driven by hand.** `bug-a-stopped-programs-error-cannot-be-read-by-a-client` fixed what made those three windows empty, and this pass did not exercise them; the page says so.
- **Breakpoints and stepping were not re-driven by hand** in this pass - the previous pass covers them and the coverage scripts pin the engine side - so if a reviewer wants one more real check, a breakpoint hit in the second client is the gesture that exercises the new wait against a genuine break rather than a `Debug.Pause()`.
- **`tests/UI.Tests/DebuggerPauseWaitTest.cs` starts a server**, which makes it the third fixture in that project to do so (the project file's comment is updated). It adds about 5 s to that project's run.

## What to look at

- The threading in `PauseWaitLoop`: the `_pauseWaitThread` identity check as both the stop signal and the uniqueness guarantee, the `finally` that clears the field only when it still refers to the running thread, and the decision never to join.
- The error path: one report through `Warnings` and then the thread ends, with a nested `catch` that swallows a failure to marshal. Is "report once, then stop watching" the right behaviour for a connection that has dropped, given `DataphoriaDisconnected` also ends it?
- The marshalled read, described above - whether the extra work on the user-interface thread is the right trade against calling the utility process from two threads.
- Whether `IsWaitingForPause` deserves to be public surface. It is what the third case asserts on, and it states an invariant of the class, but it exists partly because that invariant is otherwise unobservable.
