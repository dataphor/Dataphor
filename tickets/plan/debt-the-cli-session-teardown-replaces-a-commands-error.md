description: When a command of the Dataphor command-line tool fails and closing its connection to the server then fails too, the tool reports the closing error and loses the one that explains what went wrong. Make every command close its connection so that the command's own error is reported, with the closing error shown beneath it.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/D4Commands.cs, src/hosts/Cli/LibraryCommands.cs, src/hosts/Cli/ServerCommands.cs, src/hosts/Cli/ReplCommand.cs, docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md
tradeoffs: No user has reported it and it needs the connection's teardown to fail right after a command failed, which is rare; the fix reshapes ten command bodies into lambdas for a double failure nobody has seen.
----
Found while working `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it`, which applied the rule on `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` (the work's error propagates; a cleanup error after it is attached to it, not raised in its place) to every site that stops a server process. That ticket left the command-line tool's *session* teardown alone, because it is not a process stop, except in the two commands where the teardown and the stop were one nest (`server set-admin-password` and `repl`), which it converted by hand.

## What goes wrong

Every other command opens its connection with `using (ConnectedSession session = connection.Connect(parseResult)) { ... }`. `ConnectedSession.Dispose` runs the teardown `ConnectionOptions` gave it: `DataSession.Dispose` for a connection to a server, or `engine.Disconnect` then `engine.Stop` for an engine started in this process (`--in-process`). A `using` disposes in a `finally`, so if the command's work throws and the teardown throws too, the teardown's error replaces the work's, and `Failure.Report` prints the teardown's error. The same shape sits in `ConnectionOptions` itself: `catch { dataSession.Dispose(); throw; }` when opening fails, `catch { engine.Stop(); throw; }` when connecting to an in-process engine fails, and `try { engine.Disconnect(session); } finally { engine.Stop(); }` inside the in-process teardown.

Measured 2026-12-18: eight `using (ConnectedSession` blocks remain - `CatalogCommands.cs` (3), `D4Commands.cs` (1), `LibraryCommands.cs` (4) - found with `grep -rn "using (ConnectedSession" src/hosts/Cli`.

## Expected behaviour

The rule on the architecture page, for every command: a command that fails reports its own error, with a teardown failure after it attached (the tool's printer, `Failure.Describe` in `src/hosts/Cli/Program.cs`, already prints attachments as `while cleaning up afterwards:` lines); a command that succeeds and whose teardown fails reports the teardown's error, as today. The Ctrl+C path, where `ConnectedSession` tears down from its `Console.CancelKeyPress` handler, keeps working.

## Shape to prefer

Make the wrong shape impossible to write rather than fixing ten sites one by one: give `ConnectionOptions` (or `ConnectedSession`) one method that opens the session, runs a command's work and tears down through `ExceptionUtility.RunThenCleanup`, and stop exposing `ConnectedSession` as an `IDisposable` a command wraps in `using`. The two commands converted by hand (`ServerCommands.SetAdminPassword`, `ReplCommand.Run`) move onto it too. The three `catch`/`finally` blocks inside `ConnectionOptions` convert with `ExceptionUtility.CleanupAfterFailure` and `RunThenCleanup`. A command body that assigns a local declared outside the `using` (`catalog export` assigns `script`) has to return it from the lambda instead.

## Tests

The rule's branching is pinned by `tests/Common.Tests/CleanupFailureTest.cs`. No command can be made to fail its teardown after a failed command without injecting a failure into code this repository owns, so expect no reproduction; the existing `Cli*` fixtures in `tests/DAE.Server.Tests` (`--filter FullyQualifiedName~Cli`) show nothing else changed.
