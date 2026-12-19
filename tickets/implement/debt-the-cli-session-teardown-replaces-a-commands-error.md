description: When a command of the Dataphor command-line tool fails and closing its connection to the server then fails too, the tool reports the closing error and loses the one that explains what went wrong. Make every command close its connection so that the command's own error is reported, with the closing error shown beneath it.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/D4Commands.cs, src/hosts/Cli/LibraryCommands.cs, src/hosts/Cli/ServerCommands.cs, src/hosts/Cli/ReplCommand.cs, docs/architecture/command-line-tools/connecting.md, docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md, src/engine/Base/ExceptionUtility.cs
----
Found while working `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it`, which applied the rule on `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` to every site that stops a server process. The rule: when work fails, its error propagates; a cleanup error after it is attached to it (`ExceptionUtility.AttachCleanupFailure`), never raised in its place; when only the cleanup fails, its error propagates as before. That ticket left the command-line tool's *session* teardown alone, except in `server set-admin-password` and `d4 repl`, which it converted by hand.

## The defect

Eight commands open their connection with `using (ConnectedSession session = connection.Connect(parseResult)) { ... }` (measured 2026-12-18 with `grep -rn "using (ConnectedSession" src/hosts/Cli`: `CatalogCommands.cs` 3 - export, verify, rebuild; `D4Commands.cs` 1 - `Execute`, behind `d4 run` and `d4 eval`; `LibraryCommands.cs` 4 - list, register, test, and test `--isolate`'s `RunIsolated`). `ConnectedSession.Dispose` runs the teardown: `DataSession.Dispose` for a remote server, or `engine.Disconnect` then `engine.Stop` for `--in-process`. A `using` disposes in a `finally`, so when the command's work throws and the teardown throws too, the teardown's error replaces the work's and `Failure.Report` prints the wrong one. The same shape is in `ConnectionOptions` itself, three times: `catch { dataSession.Dispose(); throw; }` in `ConnectRemotely`, `catch { engine.Stop(); throw; }` in `ConnectInProcessTo`, and `try { engine.Disconnect(session); } finally { engine.Stop(); }` in the in-process teardown delegate.

## Design

Make the wrong shape impossible to write: commands no longer get a `ConnectedSession` at all. They hand `ConnectionOptions` their work, and it opens the session, runs the work and tears down through `ExceptionUtility.RunThenCleanup`.

```csharp
// ConnectionOptions - the only way a command gets a session.
public T OnASession<T>(ParseResult parseResult, Func<IServerSession, T> work);
public void OnASession(ParseResult parseResult, Action<IServerSession> work);
// For library test --isolate, which replaces the instance directory (today's public ConnectInProcessTo).
public T OnASessionInProcess<T>(ParseResult parseResult, ServerConfiguration configuration, Func<IServerSession, T> work);
```

The name follows the tool's existing `OnAProcess(session, delegate(IServerProcess process) { ... })` helpers. Each body is:

```csharp
ConnectedSession connected = Connect(parseResult);   // or ConnectInProcessTo(parseResult, configuration)
return ExceptionUtility.RunThenCleanup(() => work(connected.Session), connected.Close);
```

- `Connect` and `ConnectInProcessTo` become `private`. `ConnectedSession` keeps its name (the comments in `LineReader.cs` and `ReplCommand.cs` and the page `docs/architecture/command-line-tools/command-groups/d4-group.md` name it, and stay right) and stays the holder of the Ctrl+C hook, but stops being `IDisposable`: `Dispose` becomes `Close`, with the same body (unhook `Console.CancelKeyPress`, claim the teardown with `Interlocked.Exchange`, run it). `Interrupted` calls `Close`. Nothing outside `ConnectionOptions.cs` can then obtain one, so no `using` over it can be written.
- No report callback to `RunThenCleanup`: the tool prints attachments itself (`Failure.Describe` in `Program.cs` adds `while cleaning up afterwards:` lines).
- The three blocks inside `ConnectionOptions` convert as follows. `ConnectRemotely`: `catch (Exception exception) { ExceptionUtility.CleanupAfterFailure(exception, dataSession.Dispose); throw; }`. `ConnectInProcessTo`'s connect: the same with `engine.Stop`. The in-process teardown delegate: `ExceptionUtility.RunThenCleanup(() => engine.Disconnect(session), engine.Stop)` - a failed disconnect still stops the engine, and the stop's failure is attached to the disconnect's (the "several cleanup steps report the first" rule; `CleanupErrors` would do the same, `RunThenCleanup` is shorter for two steps). `engine.Start()`'s catch, which wraps rather than cleans up, is unchanged.
- Update the `ConnectedSession` remarks and the `Connect`/`ConnectInProcessTo` doc comments (`ConnectInProcessTo`'s says it is public for `library test --isolate`; that reason moves to `OnASessionInProcess`). Update the `D4Commands.Execute` remark, which says the connection is disposed "through the using".

## The ten sites

A command body that returned early from inside the `using` returns from the lambda instead; a local assigned inside and read after either becomes the lambda's return value or, where there are several, a captured local initialized at its declaration (C# definite assignment cannot see into a lambda).

- **`d4 run`/`d4 eval`** (`D4Commands.Execute`): `return connection.OnASession(parseResult, session => writer.Write(session, script ?? String.Empty, locator) ? ExitCode.Success : ExitCode.Failure);`.
- **`catalog export`**: the lambda returns the script, or `null` after writing the "not registered" message; the caller returns `ExitCode.Failure` on `null`. `EvaluateString` never returns null (its `Evaluate` defaults a nil to `String.Empty`), so null is unambiguous - say so in a one-line comment.
- **`catalog verify`**: `objectsChecked` and `timer` are two values; initialize them (`= 0`, `= null`) and assign inside an `Action` body. The stopwatch still starts inside the session, as its comment requires.
- **`catalog rebuild`**: the lambda returns `int?` - `ExitCode.Failure` where a registration failed (after its output line), `null` otherwise; `scriptsRun`, `failedScripts` and `stopped` are already initialized captured locals. The caller returns the code when it has one and falls through to the existing summary otherwise.
- **`library list`**: `entries = connection.OnASession(parseResult, FromTheServer);`.
- **`library register`**: the lambda returns `bool` (all registered); the caller returns `ExitCode.Failure` on false and keeps the success message after the `try`.
- **`library test`** (shared mode): the lambda returns `int?` - `DocumentsToRun`'s non-success code, or `null` after the documents ran; `results` is already a captured list. `documents` is a local of the lambda.
- **`library test --isolate`** (`RunIsolated`): inside the `while`, `int? exit = connection.OnASessionInProcess(parseResult, configuration, session => { ... })`, returning the code for each of the two early exits (`DocumentsToRun` failed; no documents, which returns `ExitCode.Success`) and `null` after a document ran; `if (exit.HasValue) return exit.Value;`. `documents` and `index` are captured locals assigned in the lambda (`out documents` to a captured local compiles). The command's `finally` that deletes the isolation directory needs no change: `DeleteTheIsolationDirectory` reports and never throws.
- **`server set-admin-password`** and **`d4 repl`**: replace `ConnectedSession session = connection.Connect(parseResult); ExceptionUtility.RunThenCleanup(() => ..., session.Dispose)` with `connection.OnASession(parseResult, session => ...)`, keeping the inner `RunThenCleanup` that stops the process (and the repl's "A transaction is still open" line before the stop). Delete the two comments saying the teardown "is not a using"; the reason now lives on `OnASession`.

## Documentation

- `docs/architecture/command-line-tools/connecting.md` (466 words), first paragraph of *The two connection shapes*: say that a command never holds the session itself - it hands `ConnectionOptions.OnASession` its work, which opens the session, runs the work and tears the session (and an in-process engine) down afterwards by the rule on `when-cleanup-fails-too.md`, so a failed command reports its own error with a teardown failure beneath it; Ctrl+C runs the same teardown from a handler. Link the cleanup page relatively (`../how-an-error-is-reported/when-cleanup-fails-too.md`).
- `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` is at 1,435 words of a 1,500 cap. Add at most one short sentence to *Where a caller stops a process*, e.g. "The command-line tool's session teardown follows it too, through `ConnectionOptions.OnASession`." Run `python tools/docs-size-check/check_size.py` and the link check from `.github/workflows/docs.yml`'s *Documentation links* step.
- No migration note: the `dataphor` tool is new in 4.0, so no 3.1 application, script or extension can notice this.

## Edge cases & interactions

- **Work fails, teardown fails**: the work's error is reported, the teardown's printed as `  while cleaning up afterwards: ...`. Verified by inspection: every command reaches `ExceptionUtility.RunThenCleanup`, whose branches `tests/Common.Tests/CleanupFailureTest.cs` pins.
- **Work succeeds, teardown fails**: the teardown's error propagates to the command's `catch` and `Failure.Report`, as today. Inspection.
- **Connecting fails**: no `ConnectedSession` exists and the work does not run; the session or engine the connect had begun is cleaned up inside `Connect` with `CleanupAfterFailure`, the connect error reported with any cleanup error attached. Inspection.
- **In-process disconnect fails**: `engine.Stop` still runs (an engine left running holds the catalog store open), and its failure is attached to the disconnect's. Inspection.
- **Ctrl+C during the work**: `Interrupted` claims the teardown and runs it; when the work later unwinds, `Close` finds nothing to claim and does nothing. The handler is unhooked on every path out, because `Close` is the cleanup. Inspection - unchanged mechanism, only the method name.
- **An early return inside the old `using`**: each must still tear down before the command returns. With the lambda this is structural (the return leaves the lambda, then `RunThenCleanup` runs the cleanup). Check by reading each of the ten sites against the list above; the `Cli*` fixtures cover most exit paths (`--isolate` with no matching document, export of an unregistered library, a failed registration).
- **`--isolate`'s directory deletion** runs after the last engine stopped, as before: `OnASessionInProcess` returns only after the teardown. Inspection.
- **Behaviour otherwise identical**: output, exit codes and the order of lines on both streams must not change. Shown by the existing `Cli*` fixtures.

## Tests

No new test. The rule's branching is pinned by `CleanupFailureTest`, and reaching a teardown failure after a failed command would need a failure injected into code this repository owns: the `Cli` assembly has no `InternalsVisibleTo` by convention (see the remarks in `LineReader.cs` and `ReplCommand.cs`), and the fixtures drive the tool through `Program.Run`. Say so in the handoff.

Run, after `dotnet build Dataphor.slnx`:

```
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Cli[A-Z]'"
```

(`Cli[A-Z]` rather than `FullyQualifiedName~Cli`, which also matches every `Client*` fixture.) Name it in the handoff.

## TODO

- Add `OnASession` (both overloads) and `OnASessionInProcess` to `ConnectionOptions`; make `Connect` and `ConnectInProcessTo` private; turn `ConnectedSession.Dispose` into `Close`, drop `IDisposable`, update its remarks.
- Convert the three `catch`/`finally` blocks inside `ConnectionOptions` with `CleanupAfterFailure` and `RunThenCleanup`.
- Convert the eight `using` sites and the two hand-converted sites as listed above; `grep -rn "ConnectedSession\|session.Dispose" src/hosts/Cli` should then hit only `ConnectionOptions.cs` and the comments named under *Design*.
- Update the doc comments named under *Design*.
- Update `connecting.md` and add the one sentence to `when-cleanup-fails-too.md`; run the size check and the link check.
- Build, run the `Cli[A-Z]` fixtures, and preserve each file's tabs, CRLF and byte-order mark (`ConnectionOptions.cs` has one).
