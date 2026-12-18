description: When an operation fails and stopping the server process it ran on fails too, Dataphor used to report the stop's error and lose the one that explains what went wrong. Every place that stops a process after its work now reports the original error, with the stop's error shown beneath it.
prereq: keep-the-first-error-when-cleanup-fails-too, the-engine-keeps-the-first-error-when-its-own-cleanup-fails
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Utility.cs, src/engine/Server/Runtime.Instructions/LibraryNodes.cs, src/engine/Server/NativeCLI/NativeServer.cs, src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/LibraryCommands.cs, src/hosts/Cli/ScriptResultWriter.cs, src/hosts/Cli/ServerCommands.cs, src/hosts/Cli/ReplCommand.cs, src/client/DAE.Client/ScriptExecutionUtility.cs, src/client/DAE.Client.Provider/Connection.cs, src/client/Frontend.Client/DataAction.cs, src/client/Frontend.Client/Pipe.cs, src/client/Frontend.Client/Utility.cs, src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/TextEditor/D4Editor.cs, src/windows/Dataphoria/TextEditor/ScriptExecutor.cs, docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md, docs/migration-notes/extensions-platform.md, tools/docs-migration-notes/pages.tsv
----
Last of three tickets from GitHub issue #104. `keep-the-first-error-when-cleanup-fails-too` added the rule and the helpers (`ExceptionUtility.RunThenCleanup`, `CleanupAfterFailure`, `CleanupErrors` in `src/engine/Base/ExceptionUtility.cs`), and `the-engine-keeps-the-first-error-when-its-own-cleanup-fails` applied them to the engine's own teardown. This ticket applies them where a caller stops a process. The rule is on `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md`: the work's error propagates; a cleanup error after it is attached to it (and, inside the engine, logged); a cleanup error with no error before it propagates as before.

## What changed, site by site

Every `try { work } finally { cleanup }` became `ExceptionUtility.RunThenCleanup(work, cleanup[, report])`, nested innermost-first where there was a nest, and every `catch { cleanup; throw; }` became `catch (Exception failure) { ExceptionUtility.CleanupAfterFailure(failure, cleanup[, report]); throw; }`. Each nest was converted at every level that talks to the server, in the order it ran before.

Engine (report = the server log, `Engine.LogError`, captured before any cleanup runs):

- `SystemExecuteAsNode.ExecuteScript` (`SystemNodes.cs`): stop, then disconnect.
- `SystemExecuteAsyncNode.ExecuteResults`: unprepare, then stop if the script owns the process. The engine is read from the process before the stop. **No report callback here**: the catch around it now logs what it swallows, and the log prints the attachments, so a callback would log the stop's failure twice. The catch still swallows (worker thread). New `internal static SystemExecuteAsyncNode.LogSwallowedError(Engine, Exception)`, which never throws.
- `SystemExecuteMultipleNode`: the per-session cleanup loop's bare `catch { }` now logs through `LogSwallowedError` and still swallows.
- `DAEUtility.ExecuteScript` (`src/engine/DAE/Utility.cs`): unprepare, stop, disconnect. It takes an `IServer`, so the report is `Engine.LogError` only when the server is an `Engine`, otherwise none. It has no callers in the tree.
- `UpgradeLibrary` (`src/engine/Server/Runtime.Instructions/LibraryNodes.cs`): `localProgram.Stop`, then stop, then disconnect.
- `NativeServer.StartNativeSession`: the catch now uses `CleanupAfterFailure`, with the log when `_server` is an `Engine`. `StopNativeSession` itself is unchanged: it is also the plain teardown that other callers use.

Command-line tool (no report):

- `CatalogCommands.OnAProcess`, `LibraryCommands.OnAProcess` and `ScriptResultWriter.WriteOnItsOwnProcess`: one line each, through the generic overload.
- `ServerCommands.SetAdminPassword` and `ReplCommand.Run`: the stop **and** the `using (ConnectedSession ...)` around it, since the session's teardown is the outer level of the same nest. The `using` became `RunThenCleanup(..., session.Dispose)`. The REPL's "A transaction is still open" warning is still in the cleanup, before the stop.

Client libraries (no report):

- `ScriptExecutionUtility.ExecuteScript(IServerSession, ...)`: the two `out` parameters go through locals assigned inside the lambda.
- `Connection.Close` (provider, not-foreign branch): the six-deep `finally` nest is one `CleanupErrors` sequence: `OnBeforeClose`, stop, `_serverProcess = null`, disconnect, `_session = null`, `_server = null`, `_connection.Dispose()`, `_connection = null`, `ThrowIfAny()`, then `OnAfterClose()` only if nothing failed, as before. Each field assignment is where it was relative to its call. The foreign-server branch only nulls fields and is unchanged.
- `DataAction` (both execute and `DataConditionalAction.EvaluateCondition`): plan unprepare, script unprepare, stop.
- `Pipe.AsyncCancelCurrent` and `SequenceColumnUtility.SequenceChange` (`Frontend.Client/Utility.cs`): stop.

Development environment (no report):

- `Dataphoria.OpenConnection`: all four `catch { cleanup; throw; }` levels (tree, frontend session, utility process, data session), each with its field assignment after its call inside the cleanup as before.
- `Dataphoria.InternalDisconnect`: the `finally` nest is one `CleanupErrors` sequence: UI reset and `OnDisconnected`, stop, frontend session, data session, `UpdateDebugItems`, `ThrowIfAny()`. The comment on `UpdateDebugItems` now says "step" where it said "finally".
- `D4Editor.Prepare`: plan unprepare, script unprepare, stop. `D4Editor` export (`Execute(ExportType, string)`): `connection.Close()`, then stop.
- `ScriptExecutor.AsyncStop`: stop.

Docs: a section *Where a caller stops a process* on `when-cleanup-fails-too.md` (1,392 words), listing the converted sites and the two shapes left alone. The migration-notes entry from the first ticket is amended: it now says `ExecuteAs`, `ExecuteAsync` and a library upgrade are covered (a D4 `try ... except` around one now sees the operation's error), that a run of cleanup steps outside the engine (provider close, Dataphoria disconnect) also reports its first failure, and that the server log now records what `ExecuteAsync`'s worker and `ExecuteMultiple`'s cleanup swallow. Its `Look for` cell gained `ExecuteAs`, `ExecuteAsync`, `ExecuteMultiple`, and its `pages.tsv` key moved from `872b33e29c7f` to `eba56379cc24`.

## Deliberately left alone

- `LibraryCommands.Worker.Run`: swallows its stop's failure on purpose; its comment says why.
- Teardown with no work in flight, where the stop is the only error: `DAEDataSet`, `DAE.Client/Session.cs`, `Pipe.Dispose`, `DBTreeView`, `Frontend.Client.Windows/Session.AsyncFinish`, `ScriptExecutor.CleanupProcess` (already swallows) and `NativeServer.StopNativeSession`'s other callers.
- The `StopProcess` implementations and forwarding layers, and the D4 `StopProcess` operator.
- `LibraryCommands.StopTheDocument`: runs the D4 `StopProcess` operator through `Execute`, which goes through `OnAProcess` (converted); it already reports and does not raise.
- Levels of a nest that are local or UI-only, not cleanup that talks to the server: the elapsed-time `finally` in `D4Editor.Prepare` (sets a status label), and in the export the `using` blocks for the `DataSet` and `DAEDataAdapter` and the `SwitchFromSQL` `finally`. A reviewer who wants every level converted can do it; I judged the extra nesting not worth it for statements that do not fail.

## Filed

- `tickets/backlog/debt-the-cli-session-teardown-replaces-a-commands-error.md`: the command-line tool's other eight `using (ConnectedSession ...)` blocks, and the three `catch`/`finally` cleanups inside `ConnectionOptions`, have the same defect for the session teardown, which is not a process stop. It proposes making the shape impossible to write (one method that runs a command and tears down through `RunThenCleanup`) rather than ten point fixes.

## Tests

No test added, as the ticket decided: no site can be made to fail its stop after a failed operation without injecting a failure into code this repository owns. The rule's branching is pinned by `tests/Common.Tests/CleanupFailureTest.cs`. The conversions were verified by reading the `git diff -w` of each site against the old nest: the success path still raises the cleanup's own exception object (`RunThenCleanup` runs the cleanup outside its catch; `CleanupErrors.ThrowIfAny` rethrows the first failure itself), every cleanup that ran before still runs in the same order whatever an earlier one threw, and a `return` inside the `try` became the lambda's return value.

After `dotnet build Dataphor.slnx` (succeeded, no warning in any edited file):

`dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliCatalogCommandTest|FullyQualifiedName~CliCommandLineTest|FullyQualifiedName~CliD4CommandTest|FullyQualifiedName~CliLibraryCommandTest|FullyQualifiedName~CliOutputEncodingTest|FullyQualifiedName~CliReplTest|FullyQualifiedName~CliServerCommandTest|FullyQualifiedName~CliSetAdminPasswordTest|FullyQualifiedName~ProviderCommandTest|FullyQualifiedName~ProviderSchemaTableTest|FullyQualifiedName~OutOfProcessClientTest|FullyQualifiedName~NativeSessionCleanupTest|FullyQualifiedName~NativeSessionKeepAliveTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~CoreWcfProtocolTest|Name=AsyncExecution|Name=DebugBreakpoints|Name=DebugLibrary|Name=DebugStepping|Name=LibraryUpgrades|Name=ProcessStopDuringAsync|Name=SecurityLibrary|Name=ServerLink|Name=SessionAndProcessScopedTables|Name=Transaction.Isolation.Run"` - 124 passed, 1 skipped (`Transaction.Isolation.Run`, a recorded known failure), exit code 0, 4 m 17 s. The fixtures are every `Cli*` fixture (named one by one, because `~Cli` also matches `Client*`), the provider and out-of-process client fixtures that open and close a `DAEConnection`, and the native-session and protocol fixtures over `NativeServer`. The scripts are every coverage script that calls `ExecuteAs`, `ExecuteAsync` or `ExecuteMultiple` or upgrades a library.

Docs: `check_size.py` (0 over), `check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage` (0 errors), `check_notes.py` (0 errors).

## Known gaps

- **The Dataphoria and Frontend.Client sites are checked by compile and reading only.** Nothing in `tests/UI.Tests` drives Dataphoria's connect, disconnect, prepare or export, a `DataAction`, `SequenceChange` or `Pipe.AsyncCancelCurrent`; Dataphoria's smoke case is parked in `debt-test-ui-smoke-dataphoria`. I did not run `tests/UI.Tests`. Review may want `FormActivationRoundTripTest` and `WindowsClientSmokeTest` in its wider ring, since they start Frontend sessions.
- **Double logging, by inspection.** Engine sites pass `Engine.LogError` as the report. If the failure that carries the attachment is later logged by the engine too, the cleanup failure appears twice (the tripwire on the architecture page). I found no generic "log every error returned to a client" path, so I expect none here, but did not run with logging on to see.
- The connect `catch` levels in `Dataphoria.OpenConnection` that only clear UI state (`_serverNode`, `_explorer.Nodes.Clear()`) were converted too, for uniformity with the other three levels.
- `ExecuteResults` now reads the process as `ServerScript.Process` (a `ServerProcess`) instead of `IServerScript.Process`; the caller already casts the script to `ServerScript`, so this changes nothing reachable.
