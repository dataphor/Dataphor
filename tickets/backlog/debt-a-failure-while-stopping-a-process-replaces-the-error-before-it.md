description: When an operation fails and the cleanup after it fails too, Dataphor reports the cleanup's error and loses the one that explains what went wrong. Callers should keep the original error and report the cleanup failure as secondary.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/hosts/Cli/LibraryCommands.cs, src/engine/DAE/Server/ServerTransaction.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerSession.cs, src/client/DAE.Client/ScriptExecutionUtility.cs
tradeoffs: After pull request #105, no known path reaches it, so it guards against the next unknown cleanup failure rather than one anyone has seen. Deciding how a secondary failure is reported (logged, attached or dropped) is a small design choice that touches many call sites.
----
Found through GitHub issue #104 (see `bug-a-failed-registration-reports-its-own-library-as-not-found`). That issue's reporter names this as a second arm, and their fix, pull request #105, deliberately leaves it out.

## What goes wrong

Much code starts a server process, does its work in `try`, and stops the process in `finally`. `LibraryCommands.OnAProcess` in `src/hosts/Cli/LibraryCommands.cs` is the instance that was hit. If the work throws and stopping the process throws too, the second exception replaces the first. The operator then sees an error about the cleanup ("Object "<library>" not found" in #104) instead of the error that explains the failure.

Two details make it worse:

- `ServerTransactions.UnprepareDeferredConstraintChecks` in `src/engine/DAE/Server/ServerTransaction.cs` collects a cleanup failure and rethrows it with `throw exception;`, which discards that exception's original stack.
- The same `throw exception;` rethrow is also at `ServerTransaction.cs` line 205 and `ServerProcess.cs` lines 444, 474 and 1951. Measured with `grep -n "throw exception;" src/engine/DAE/Server/ServerTransaction.cs src/engine/DAE/Server/ServerProcess.cs`.

`grep -rn -B3 "StopProcess(" src --include=*.cs | grep -c finally` counts 13 places where a `finally` sits within three lines before a `StopProcess` call. Not every one is this shape.

## What should hold

- An error raised while cleaning up after a failure never replaces the failure's own error. The original error reaches the caller. The cleanup error is reported as secondary, for example in the server log or attached to the original, and never silently dropped.
- A rethrown exception keeps its original stack (`ExceptionDispatchInfo.Capture(exception).Throw()`).

Before fixing call sites one at a time, decide whether the rule belongs at the seam. One option is for `ServerSession.StopProcess` / `ServerProcess.Dispose` to never raise a cleanup failure and to log it instead. The other is to fix the callers, which are the ones that know whether an error is already in flight.

## Reproduction

None is reachable today once pull request #105 is merged. A test would need to inject a failure into process disposal. Before #105, the reproduction in #104 shows it.
