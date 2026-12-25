description: Stopping a running script sometimes reports an unrelated "nil was encountered" error, when the script's own program finishes cleaning up at the same moment. The stop worked, so it should say nothing.
architecture: docs/modernization-plan.md#ws3-test-suite
files: src/engine/DAE/Server/Engine.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerSession.cs, src/hosts/Cli/LibraryCommands.cs, tests/DAE.Server.Tests/InProcessTestFixture.cs
difficulty: easy
repro: verified
----
Found while researching `bug-library-test-timeout-case-fails-on-a-slow-machine`. It is a separate defect and did not cause that failure.

## What happens

The D4 operator `StopProcess(id)` ends in `Engine.TerminateProcess` (`src/engine/DAE/Server/Engine.cs`), which aborts the process's thread, waits for it to stop executing, and then runs `((IServerSession)process.ServerSession).StopProcess(process)`. Between the last two steps the client that owns the process is told its script was aborted, and normally stops the process itself. Disposing a process sets its `ServerSession` to null, so `TerminateProcess` then dereferences null, and the caller of `StopProcess` gets "A nil was encountered where a value was expected ... Object reference not set to an instance of an object" for a stop that worked.

Seen with `dataphor library test --timeout 2` over a looping document, with the program sharing one core with six busy processes: both runs that stopped a document printed it on standard error. It did not appear in the CI failure. `ServerSession.StopProcess(int)`, the route for a user who is not an administrator, calls the same `TerminateProcess`. Dataphoria's stop button uses the same operator.

It reproduces without any timing, because `Engine.TerminateProcess` is public. In a fixture derived from `InProcessTestFixture`, this throws `NullReferenceException` at `Engine.cs:580`:

```csharp
ServerProcess process = (ServerProcess)Session.StartProcess(new ProcessInfo(Session.SessionInfo));
Engine engine = process.ServerSession.Server;
Session.StopProcess(process);
engine.TerminateProcess(process);
```

## The fix

In `TerminateProcess`, read `process.ServerSession` once into a local after `TerminateProcessThread` returns, and return when it is null: the process has already been stopped, which is what was asked for. If the owner disposes the process after that read, the second disposal is harmless: `ServerProcess.Dispose` takes the process latch and every step tolerates what an earlier disposal cleared (checked by calling `Session.StopProcess` twice on one process, which passes).

`StopProcess(id)` for a process that no longer exists when it is looked up goes on raising `ProcessNotFound`; that is a compatibility surface and is not part of this change.

## TODO

- Add the reproduction above as one test, asserting that it does not throw. Look first for an existing fixture about stopping processes; otherwise add a small one.
- Fix `Engine.TerminateProcess`, with a comment saying who else can have disposed the process.
- Correct the remarks on `StopTheDocument` in `src/hosts/Cli/LibraryCommands.cs`, which say this null dereference was fixed in `ServerProcess.Dispose`. That fix closed a different window.
- Preserve the files' tabs, line endings and byte-order-mark state.
- Build `Dataphor.slnx`, then run the new test, `CliLibraryCommandTest`, and the coverage scripts whose text calls `StopProcess` (search `tests/libraries/TestFramework.Coverage.Scripts/Documents`), all by `--filter`.
