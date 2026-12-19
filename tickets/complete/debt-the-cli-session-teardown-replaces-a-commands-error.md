description: When a command of the Dataphor command-line tool fails and closing its connection to the server then fails too, the tool used to report the closing error and lose the one that explains what went wrong. Every command now closes its connection so that the command's own error is reported, with the closing error shown beneath it.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/D4Commands.cs, src/hosts/Cli/LibraryCommands.cs, src/hosts/Cli/ServerCommands.cs, src/hosts/Cli/ReplCommand.cs, docs/architecture/command-line-tools/connecting.md, docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md, src/engine/Base/ExceptionUtility.cs
----
## What changed

The `dataphor` command-line tool applies the rule on `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` to its session teardown. The rule: when work fails, its error propagates and a cleanup error after it is attached to it (`ExceptionUtility.AttachCleanupFailure`), never raised in its place; when only the cleanup fails, its error propagates as before.

Before this change, eight commands closed their session with `using (ConnectedSession session = connection.Connect(parseResult))`. A `using` closes in a `finally`, so a teardown that failed after the command had failed replaced the command's error, and `Failure.Report` printed the wrong one. `ConnectionOptions` had the same shape three times internally.

**The new shape (in `src/hosts/Cli/ConnectionOptions.cs`).** A command no longer gets a session object at all. It hands its work to `ConnectionOptions`, which opens the session, runs the work and closes the session through `ExceptionUtility.RunThenCleanup`:

```csharp
public T OnASession<T>(ParseResult parseResult, Func<IServerSession, T> work);
public void OnASession(ParseResult parseResult, Action<IServerSession> work);
public T OnASessionInProcess<T>(ParseResult parseResult, ServerConfiguration configuration, Func<IServerSession, T> work);  // library test --isolate
```

- `Connect` and `ConnectInProcessTo` are now `private`. `ConnectedSession` keeps its name and its Ctrl+C hook, but is no longer `IDisposable`: `Dispose` is now `Close`, with the same body (unhook `Console.CancelKeyPress`, claim the teardown with `Interlocked.Exchange`, run it). With no public method returning one and no `Dispose`, no command can write a `using` over it.
- Inside `ConnectionOptions`: `ConnectRemotely`'s catch and the in-process connect's catch now use `ExceptionUtility.CleanupAfterFailure` (with `dataSession.Dispose` and `engine.Stop`). The in-process teardown is `ExceptionUtility.RunThenCleanup(() => engine.Disconnect(session), engine.Stop)`, so a failed disconnect still stops the engine and a failed stop is attached to the disconnect's error. The wrap around `engine.Start()` is unchanged.
- There is no report callback: the tool prints attachments itself (`Failure.Describe` in `Program.cs` adds `  while cleaning up afterwards: ...` lines).

**The ten sites converted:**

- `d4 run`/`d4 eval` (`D4Commands.Execute`): one-line `OnASession`.
- `catalog export`: the lambda returns the script, or `null` after writing the "not registered" message, and the caller returns `ExitCode.Failure` on `null`. A comment says why null is unambiguous: `EvaluateString` turns a nil into `String.Empty`.
- `catalog verify`: `objectsChecked = 0` and `timer = null` are assigned inside an `Action` body. The stopwatch still starts inside the session.
- `catalog rebuild`: the lambda returns `int?`, which is `ExitCode.Failure` after a failed registration and `null` otherwise. The summary after the `try` is unchanged.
- `library list`: `entries = connection.OnASession(parseResult, FromTheServer);`.
- `library register`: the lambda returns whether every library registered. The caller returns `ExitCode.Failure` on false.
- `library test` (shared mode): the lambda returns `int?`, which is `DocumentsToRun`'s refusal code or `null`.
- `library test --isolate` (`RunIsolated`): `OnASessionInProcess` returns `int?` for each of the two early exits, or `null` after a document ran. `documents` and `index` are captured locals, and `out documents` writes to the captured local.
- `server set-admin-password` and `d4 repl` had been converted by hand to `Connect` + `RunThenCleanup(..., session.Dispose)`. They now call `connection.OnASession(...)` and keep their inner `RunThenCleanup` that stops the process, and the repl keeps its "A transaction is still open" line. The two comments saying the teardown "is not a using" are gone, because that reason now lives on `OnASession`.

`grep -rn "ConnectedSession\|session.Dispose" src/hosts/Cli` now finds only `ConnectionOptions.cs` and the comments in `LineReader.cs:81` and `ReplCommand.cs:42`, which name the class's Ctrl+C handler and are still right. `docs/architecture/command-line-tools/command-groups/d4-group.md` and `docs/modernization-plan.md` mention `ConnectedSession`'s handler in the same way and are still right.

**Docs.**
- `docs/architecture/command-line-tools/connecting.md`, *The two connection shapes*, first paragraph: a command never holds the session itself. It hands `ConnectionOptions.OnASession` its work, and the teardown follows the cleanup rule (linked relatively). Ctrl+C runs the same teardown.
- `when-cleanup-fails-too.md`, *Where a caller stops a process*: one sentence, "The command-line tool's session teardown follows it too, through `ConnectionOptions.OnASession`."
- `python tools/docs-size-check/check_size.py` passes (80 files, 0 over). The link check (`python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage`) reports 0 errors.

**No migration note:** the `dataphor` tool is new in 4.0, so no 3.1 application, script or extension can notice this change.

## Behaviour to check

- **Work fails, then teardown fails:** the work's error is reported, and the teardown's is printed beneath it as `  while cleaning up afterwards: ...`. Every command now reaches `ExceptionUtility.RunThenCleanup`, and `tests/Common.Tests/CleanupFailureTest.cs` pins its branches.
- **Work succeeds, teardown fails:** the teardown's error propagates to the command's `catch` and to `Failure.Report`, as before.
- **Connecting fails:** no `ConnectedSession` exists and the work does not run. The data session or engine that the connect had started is cleaned up inside the connect with `CleanupAfterFailure`, so the connect error is reported with any cleanup error attached. Previously a failed `engine.Stop()` here replaced the connect error.
- **In-process disconnect fails:** `engine.Stop` still runs, and its failure is attached to the disconnect's error.
- **Ctrl+C during the work:** `Interrupted` claims the teardown and runs it. When the work later unwinds, `Close` finds nothing to claim. The mechanism is unchanged; only the method name is new.
- **Early returns:** an early return inside an old `using` now returns from the lambda, and `RunThenCleanup` closes the session before the command continues. The `Cli*` fixtures cover most exit paths: `--isolate` with no matching document, export of an unregistered library, and a failed registration.
- **`--isolate` directory deletion** still runs after the last engine has stopped, because `OnASessionInProcess` returns only after the teardown.
- **Everything else:** output, exit codes and the order of lines are unchanged, as the existing `Cli*` fixtures show.

## Tests

No new test, as the ticket planned. The rule's branching is already pinned by `CleanupFailureTest`. To reach a teardown failure after a failed command, a test would have to inject a failure into the tool's own code. The `Cli` assembly has no `InternalsVisibleTo` by convention (see the remarks in `LineReader.cs` and `ReplCommand.cs`), and the fixtures drive the tool through `Program.Run`. **So the work-fails-then-teardown-fails path is verified by reading the code, not by a test.**

Run after `dotnet build Dataphor.slnx` (0 warnings and 0 errors; a `--no-incremental` rebuild of `Dataphor.Cli.csproj` alone also gave 0 warnings):

- `dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Cli[A-Z]'"`: 63 passed, 0 failed, exit 0, 1 m 40 s.
- `dotnet test tests/Common.Tests --no-build --filter "FullyQualifiedName~CleanupFailureTest"`: 5 passed, exit 0.

## Points for the reviewer

- `ConnectedSession` stays a top-level `internal` class in `ConnectionOptions.cs`, not a private class nested inside `ConnectionOptions`. Nesting it would stop other files from even naming it, but that would mean re-indenting the class. Without `IDisposable` and with both connect methods private, no other file can get one anyway.
- Overload choice between the two `OnASession` methods: lambdas that return a value bind to `Func<IServerSession, T>`. Block lambdas with no `return` bind to `Action<IServerSession>` (used by `catalog verify` and `set-admin-password`). The method group `FromTheServer` binds to the `Func` overload. The build checks all of this.
- The lambdas mutate captured locals (`scriptsRun`, `failedScripts` and `stopped` in rebuild, `results` in test, `documents` and `index` in `--isolate`). This is the same data flow as before, now through a closure.

## Review findings

Read the implement diff (`ticket(implement): debt-the-cli-session-teardown-replaces-a-commands-error`) before the handoff, then `ConnectionOptions.cs`, `ExceptionUtility.RunThenCleanup`/`CleanupAfterFailure` and `Failure.Describe` in `Program.cs` whole.

**Checked, and right:**
- **The rule at every site.** All ten former `using`/hand-written teardown sites now go through `OnASession`/`OnASessionInProcess`, which call `ExceptionUtility.RunThenCleanup(work, connected.Close)`. `grep -rn "ConnectedSession\|connection.Connect(" src/hosts/Cli` finds only `ConnectionOptions.cs` and the two still-correct Ctrl+C comments. `Connect` and `ConnectInProcessTo` are private and `ConnectedSession` is no longer `IDisposable`, so the old shape cannot come back from another file.
- **Nested attachment is printed.** The in-process teardown attaches a failed `engine.Stop` to the disconnect's error, and `OnASession` then attaches that error to the work's error. `Failure.AppendCleanupFailures` recurses into each attached failure, so both lines appear under the work's error.
- **Connect failures.** `ConnectRemotely` and the in-process connect now attach a failed `Dispose`/`Stop` to the connect error with `CleanupAfterFailure`, where a failed cleanup used to replace it. The `engine.Start()` wrap is unchanged.
- **Early exits and captured state.** `catalog export` uses `null` to mean "nothing to write", which is unambiguous because `EvaluateString` maps nil to `String.Empty`. `catalog rebuild`, `library register` and `library test` (both modes) return their early exit codes out of the lambda, and the session is closed before the caller returns them. In `--isolate`, `RunIsolated` returns only after the engine has stopped, and `Test`'s `finally` deletes the isolation directory after that, as before. The no-documents path still returns `ExitCode.Success` from `RunIsolated` and goes on to the summary, as before.
- **Ctrl+C.** `Interrupted` still claims the teardown with `Interlocked.Exchange`, and a later `Close` finds nothing left to run. The mechanism is unchanged.
- **Docs.** `connecting.md` and `when-cleanup-fails-too.md` were updated. `d4-group.md`, the plan's `tool-d4-repl` row, `LineReader.cs:81` and `ReplCommand.cs:42` name `ConnectedSession`'s Ctrl+C handler, and that is still accurate. No migration note is needed: the `dataphor` tool is new in 4.0.

**Found and fixed in this pass:**
- **Minor, fixed:** the `ConnectedSession` remark said only the OnASession methods close one, but the Ctrl+C handler closes one too. Reworded in `ConnectionOptions.cs`.

**Major findings:** none. The change is confined to the tool's own session handling and changes no compatibility surface.

**Tripwires:** none new. The `try`/`finally` that disposes the evaluated value in `LibraryCommands.Evaluate` and `CatalogCommands`' value readers has the same shape this ticket removed, but it is a value dispose, not a teardown that can fail in a way that matters, and it is outside this ticket's scope. No ticket or note was filed for it.

**Tests:** none added or cut. Per the project rule, a behaviour change owes a characterization test. The rule's branching is already pinned by `CleanupFailureTest`, and every exit path of the converted commands is exercised by the `Cli*` fixtures. To reach "work fails, then teardown fails" through the tool, a test would need fault injection into `dataphor`'s internals, which the assembly does not expose by convention. That path is verified by reading the code, as the handoff said, and I agree that is the right call.

**What was run** (after `dotnet build Dataphor.slnx`: 0 errors, no new warnings from `Dataphor.Cli`):
- `dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Cli[A-Z]'"` returned 63 passed and 0 failed, exit 0, in 1 m 38 s. These are every fixture of the tool. The diff touches nothing outside `src/hosts/Cli` and two docs pages, so this is the whole neighbouring ring.
- `dotnet test tests/Common.Tests --no-build --filter "FullyQualifiedName~CleanupFailureTest"` returned 5 passed.
- No engine area was touched, so no coverage scripts were run.
