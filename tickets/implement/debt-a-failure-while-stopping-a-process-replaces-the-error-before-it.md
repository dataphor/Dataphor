description: When an operation fails and stopping the server process it ran on fails too, Dataphor reports the stop's error and loses the one that explains what went wrong. Change every place that stops a process after its work so the original error is reported and the stop's error is shown beneath it.
prereq: keep-the-first-error-when-cleanup-fails-too, the-engine-keeps-the-first-error-when-its-own-cleanup-fails
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/hosts/Cli/LibraryCommands.cs, src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/ScriptResultWriter.cs, src/hosts/Cli/ServerCommands.cs, src/hosts/Cli/ReplCommand.cs, src/client/DAE.Client/ScriptExecutionUtility.cs, src/client/DAE.Client.Provider/Connection.cs, src/client/Frontend.Client/DataAction.cs, src/client/Frontend.Client/Pipe.cs, src/client/Frontend.Client/Utility.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Utility.cs, src/engine/Server/Runtime.Instructions/LibraryNodes.cs, src/engine/Server/NativeCLI/NativeServer.cs, src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/TextEditor/D4Editor.cs, src/windows/Dataphoria/TextEditor/ScriptExecutor.cs
----
Found through GitHub issue #104 (see `bug-a-failed-registration-reports-its-own-library-as-not-found`). That issue's reporter named this as a second arm, and their fix, pull request #105 (merged as `2a18bd01`), deliberately left it out. This is the last of three tickets. `keep-the-first-error-when-cleanup-fails-too` adds the rule and the helpers in Base. `the-engine-keeps-the-first-error-when-its-own-cleanup-fails` applies them inside the engine's own teardown. This ticket applies them where a caller stops a process.

## What goes wrong

Many call sites start a server process, do their work in `try`, and stop the process in `finally`. `LibraryCommands.OnAProcess` in `src/hosts/Cli/LibraryCommands.cs` is the instance that was hit. If the work throws and `StopProcess` throws too, the second exception replaces the first. The operator then sees "Object "<library>" not found" (#104) instead of the error that explains the failure. A `catch { StopProcess(...); throw; }` block has the same defect, because a throw from `StopProcess` leaves the catch before the `throw;` runs.

The rule (decided in the prereq; read `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md`, which that ticket writes): the original error propagates unchanged; a cleanup error that follows it is attached to it and, on the engine side, also logged; a cleanup error with no error before it propagates exactly as today. The seam (`StopProcess` never throwing) was rejected there, for the reasons recorded in that ticket.

## How each site is converted

- `try { work } finally { cleanup }` → `ExceptionUtility.RunThenCleanup(() => work, () => cleanup[, report])`. The generic overload is for work that returns a value.
- `catch { cleanup; throw; }` → `catch (Exception failure) { ExceptionUtility.CleanupAfterFailure(failure, () => cleanup[, report]); throw; }`.
- A nest of several cleanups (unprepare, then stop, then disconnect) must convert **every level of the nest**, not only the stop. Otherwise an outer `Disconnect` that throws still replaces the error. Either nest `RunThenCleanup` calls, innermost cleanup first, or use one `CleanupErrors` for the cleanup half. Keep the order the cleanups run in today.
- **Engine-side sites** (anything under `src/engine`) pass the server's log as `report`. Capture the `Engine` before the cleanup runs, because the process and session may be gone after it. The attachment does not cross the WCF boundary, so the log is the only record the server keeps. Client-side sites pass nothing.
- **`out` parameters** (`ScriptExecutionUtility.ExecuteScript` has two): assign locals inside the lambda and copy them to the `out` parameters after the call.

## Sites to convert

Classified from `grep -rn "StopProcess(" src --include=*.cs`, measured 2026-12-18. Line numbers are approximate.

Engine and server (pass the server log):

- `SystemExecuteAsNode.ExecuteScript`, `src/engine/DAE/Runtime.Instructions/SystemNodes.cs` ~1497-1515: stop, then disconnect.
- `src/engine/DAE/Utility.cs` ~20-45: unprepare the script, stop, then disconnect.
- `src/engine/Server/Runtime.Instructions/LibraryNodes.cs` ~1090-1110 (the library upgrade): `localProgram.Stop`, stop, then disconnect.
- `NativeServer.StartNativeSession`, `src/engine/Server/NativeCLI/NativeServer.cs` ~25-40: `catch { StopNativeSession(...); throw; }`.
- Two bare `catch { }` blocks around a process stop, which drop the failure silently today: `SystemExecuteAsyncNode.ExecuteResults` (SystemNodes.cs ~1573) and the per-session cleanup loop after the parallel execution (~1745). Both keep swallowing, because one runs on a worker thread where an escape would end the program and the other's `NOTE:` says it never throws. They now log what they swallow through the server log rather than nothing. In `ExecuteResults`, get the server from the process before stopping it.

Command-line tool:

- `CatalogCommands.OnAProcess` (~1180), `LibraryCommands.OnAProcess` (~1860), `ScriptResultWriter.WriteOnItsOwnProcess` (~65), the set-password block in `ServerCommands` (~938-946).
- `ReplCommand` (~80-89): keep the "A transaction is still open" warning in the cleanup, before the stop, as today.

Client libraries:

- `ScriptExecutionUtility.ExecuteScript(IServerSession, …)`, `src/client/DAE.Client/ScriptExecutionUtility.cs` ~35-45.
- `Connection.Close`, `src/client/DAE.Client.Provider/Connection.cs` ~320-350: `OnBeforeClose`, then stop, then null the field and disconnect, then whatever the outer `finally` blocks do. Convert the whole nest.
- `src/client/Frontend.Client/DataAction.cs` ~315-332 and ~380-398: unprepare the script, then stop.
- `src/client/Frontend.Client/Pipe.cs` ~410-422 (the stop-the-current-process helper) and `src/client/Frontend.Client/Utility.cs` ~45-65.

Development environment:

- `src/windows/Dataphoria/Dataphoria.cs` ~443 (`catch { stop the utility process; throw; }` during connect) and ~490-530 (the disconnect nest: UI reset and `OnDisconnected`, then stop the utility process, then dispose the frontend session, then the data session). Keep the field assignments (`_utilityProcess = null` and the rest) exactly where they are relative to their calls.
- `src/windows/Dataphoria/TextEditor/D4Editor.cs` ~395-403 and ~688-697, and `ScriptExecutor.cs` ~108-118.

## Sites deliberately left alone

Record the reason in the handoff, not in code:

- `LibraryCommands.Worker.Run` (~1385). It swallows its stop's failure on purpose, and its comment says why.
- Teardown with no work in flight, where the stop is the whole job and its failure is the only error: `DAEDataSet` (~271), `DAE.Client/Session.cs` (~305), `Pipe.Dispose` (~103-104), `DBTreeView`, `Frontend.Client.Windows/Session.AsyncFinish` (~846).
- The `StopProcess` implementations and their forwarding layers: `ServerSession`, `Engine` (~570), `RemoteServerSession`, `RemoteServerProcess`, `LocalSession`, `LocalProcess`, `ClientSession`, and the D4 `StopProcess` operator (SystemNodes ~2014-2016).

## Edge cases & interactions

- **Success path unchanged.** At every site, work that succeeds followed by a stop that fails must still raise the stop's error to the caller, as the same exception object. `RunThenCleanup` does this. A hand-written conversion must too. Verify by inspection, site by site.
- **Cleanup order and completeness.** In a nest, every cleanup that ran before must still run, in the same order, whatever an earlier one threw. Verify by inspection against the old nest.
- **A `return` inside the `try`** (the `OnAProcess` helpers, `WriteOnItsOwnProcess`) becomes the lambda's return value through the generic overload.
- **Exceptions that end a thread.** None of these sites runs under `Thread.Abort` on .NET 10, and the engine aborts cooperatively, so no special case. Verify by inspection.
- **Over the wire.** At client sites the process's stop may fail in transport (a WCF fault or a closed channel). That failure is attached exactly like a server-side one. No contract changes.
- **The D4-visible case.** `ExecuteAs`, `ExecuteAsync` and a library upgrade run inside D4, so a D4 `try … except` handler around them now sees the original error rather than the stop's when both fail. The prereq's migration-notes entry covers this. Confirm its wording still matches.

## Tests

The rule's branching is pinned by `CleanupFailureTest` (prereq). No call site can be made to fail its stop after a failed operation without injecting a failure into the repository's own modules, so this ticket adds no reproduction. Issue #104's reproduction stopped working once #105 landed, which is why the original ticket said no path reaches this today. Verify the conversions by inspection, then run the existing fixtures over the converted code after `dotnet build Dataphor.slnx`. Find them by name with `grep -rl "OnAProcess\|ExecuteAs\|ExecuteAsync\|ScriptExecutionUtility\|Cli" tests/DAE.Server.Tests --include=*.cs`. At least the `Cli*` fixtures (`--filter FullyQualifiedName~Cli`), the coverage scripts that call `ExecuteAs`/`ExecuteAsync` (find them with `grep -l "ExecuteAs" ` under the coverage scripts' `Documents/` and filter them by `Name=`), and the provider and native fixtures that open and close a connection. Name every filter in the handoff.

## TODO

- Convert each listed site as described, preserving each file's tabs, CRLF and byte-order-mark state.
- Engine sites: pass the server log; make the two bare `catch { }` blocks log.
- Add one sentence to `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` saying that process-stop call sites follow the rule, with the list of deliberately unconverted shapes (teardown with no work in flight, and the `StopProcess` implementations themselves). Run the size check.
- Build; run the targeted fixtures and scripts; list them in the handoff.
