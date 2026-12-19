# When the cleanup fails too

Which error is reported when work fails and the cleanup after it fails as well, the helpers every such site uses, and where the second error is shown. Part of the [Dataphor architecture](../../architecture.md); what an error carries, and everything that shows it, are on the parent page, [how-an-error-is-reported.md](../how-an-error-is-reported.md).

## The defect

C# gives `try { work } finally { cleanup }` room for one exception. If the work throws and the cleanup throws too, the cleanup's exception replaces the work's, and the caller sees an error about the cleanup instead of the one that explains what failed: in GitHub issue #104 the caller saw *Object "<library>" not found*, raised while a process was being stopped, in place of the error before it. A `catch { cleanup; throw; }` block does the same, and so do the engine's loops that run several cleanup steps, remember only the last failure and rethrow it with `throw exception;` - which also throws away the stack it was raised with.

## The rule

The rule belongs to the caller, because only the caller knows whether an error is already in flight:

- Work fails, cleanup succeeds: the work's error propagates unchanged, with its stack.
- Work fails, cleanup fails: the work's error propagates. The cleanup's error is **attached** to it as a secondary failure and, where the caller supplies one, handed to a report callback - a site inside the engine passes the server log. It never propagates and is never dropped.
- Work succeeds, cleanup fails: the cleanup's error propagates, as it always has. It is the only error.
- A run of several cleanup steps runs every step, reports the **first** failure and attaches each later one to it, in order.

Two other designs were rejected. Having the seam itself - `ServerSession.StopProcess` or `ServerProcess.Dispose` - log a cleanup failure instead of raising it would hide the only error a caller with no other problem gets (that rolling back the transaction a script left open failed, say); it would also change what a client sees from `StopProcess` over the wire and cover only the in-process engine, since a client's own `StopProcess` can still fail in transport. Wrapping both errors in an `AggregateException` would change the exception type and the error code a caller sees, and callers catch by both.

## The helpers

They are in `src/engine/Base/ExceptionUtility.cs`, assembly `Alphora.Dataphor`, namespace `Alphora.Dataphor`, which every assembly that stops a process references.

| Member | Replaces or does |
|---|---|
| `ExceptionUtility.RunThenCleanup(work, cleanup, report)`, and an overload taking a `Func<T>` that returns the work's result | `try { work } finally { cleanup }` |
| `ExceptionUtility.CleanupAfterFailure(failure, cleanup, report)` | the cleanup in `catch (Exception failure) { cleanup; throw; }`; it never throws, so the `throw;` after it still rethrows `failure` |
| `ExceptionUtility.AttachCleanupFailure(failure, cleanupFailure)` | records one failure on another by hand |
| `ExceptionUtility.GetCleanupFailures(exception)` | the failures attached to an exception, oldest first; empty when there are none |
| `CleanupErrors`: `Run(step)`, `Add(exception)`, `Exception`, `ThrowIfAny()` | a sequence of steps that must all run: the first failure recorded becomes `Exception`, each later one is attached to it |

The report callback is optional in all three places it appears. `RunThenCleanup` catches rather than using a `finally`, because only a catch can see which exception is in flight, and rethrows with `throw;`, which keeps the work's stack. `CleanupErrors.ThrowIfAny` rethrows through `ExceptionDispatchInfo.Throw`, which keeps the first failure's stack as well.

Everything that runs while an error is in flight - `AttachCleanupFailure`, `CleanupAfterFailure` and its call to the report callback, and `GetCleanupFailures` - never throws, because a throw there would be the defect these helpers exist to fix. Where an attachment cannot be recorded (an exception type whose `Data` is missing or read-only, refuses the value, or holds something else under the key), and where a report callback throws, the cleanup failure is written to `System.Diagnostics.Trace` instead. A cleanup that throws the very exception in flight - one that rethrows a stored error can - is not attached to itself. Attachments are added on the thread that caught the failure, and nothing locks.

## Where the engine applies it

The engine's own teardown follows the rule. Disposing a process (`ServerProcess.InternalDispose`) runs its steps - leave the application transaction, roll back, close cursors, device sessions and server links, stop the process program, unprepare scripts and plans, and last fire `Disposed` - as one `CleanupErrors` sequence in a fixed order, where it used to be a nest of `finally` blocks. The loops that unprepare plans, scripts, batches and deferred constraint checks, and the one that rolls back each participant of a transaction, collect with `CleanupErrors` too. A commit that fails and whose rollback then fails reports the commit's error with the rollback's attached.

One case is deliberately left out: when a call fails and the rollback after it fails as well, the engine raises `RollbackError` with the call's error as its inner exception. The original is reachable there already, and the error code is what applications catch, so it is kept; a `NOTE:` at `ServerProcess.EndTransactionalCall` records the revisit condition.

## Where a caller stops a process

Every site that starts a process, does its work and then stops it follows the rule too - the command-line tool's helpers, `ScriptExecutionUtility`, the ADO.NET provider's `Connection.Close`, the Frontend actions, the development environment's connect, disconnect, prepare and export, and inside the engine `ExecuteAs`, `ExecuteAsync`, `ExecuteMultiple`, a library upgrade, a native session's start and System.Integration's `Copy` and `Insert` - and each converts the whole nest, so a disconnect or unprepare around the stop cannot replace the error either. The command-line tool's session teardown follows it too, through `ConnectionOptions.OnASession`. A site inside the engine passes the server log as the report callback, except where its own catch logs the failure with its attachments; `ExecuteAsync`'s worker and `ExecuteMultiple`'s per-session cleanup still swallow what they catch, and now log it; the latter runs each session's unprepare, stop and disconnect whatever the step before did. Two shapes are left as they were: a teardown with no work in flight, where the stop is the whole job and its failure the only error (a data set or session closing, a pipe disposing, the Windows client finishing an asynchronous call), and the `StopProcess` implementations and the layers that forward them.

## Where an attachment is kept

An attachment is a `List<Exception>` in the failure's `Exception.Data`, under the key `Alphora.Dataphor.CleanupFailures`, and it exists **in this process only**. The fault contract has no field for it and gains none - contract shapes are a compatibility surface - so an error that crosses the wire arrives without its attachments. That is why a site inside the engine also passes the server log as the report callback, so the second error is recorded on the server whatever reaches the client. One consequence to watch: where the failure itself is later written to the same log by `Engine.LogError`, which prints its attachments, the cleanup failure appears there twice. That happens today when the server's `LogErrors` setting is on: `Engine.WrapException` then logs every error returned to a client, a failed stop's own error included. If that turns into noise, such a site can pass no report callback. A `DataphorException` copy constructor, which flattens an exception into a new one, does not carry `Data` over either, so an attachment on an exception flattened that way is lost; a `NOTE:` at `AttachCleanupFailure` records that decision and when to revisit it.

## Where an attachment is shown

- `ExceptionUtility.DetailedDescription` prints, after each level of the inner-exception chain, every failure attached to that level, each under a `---- While cleaning up afterwards ----` heading and described in full the same way. That one change reaches everything the parent page lists under [where the two are shown](../how-an-error-is-reported.md#where-the-two-are-shown): the Windows client's exception dialog and error list, the development environment's exception form, `System.Diagnostics.GetDetailedErrorDescription`, the server log and the reason recorded against a library that failed to register.
- `ExceptionUtility.BriefDescription` is unchanged. It is the short form, and the provider's command errors embed it in a message.
- The command-line tool's own printer, `Failure.Describe` in `src/hosts/Cli/Program.cs`, adds one line per attached failure after the chain of causes, `  while cleaning up afterwards: <message>`. It reads them from every level of the chain, because some wrappers put the exception that carries them in their inner exception.

Both printers keep the set of exceptions already described and skip an attachment that is in it, so a cycle - A attached to B attached to A - ends.

`tests/Common.Tests/CleanupFailureTest.cs` holds the three branches of `RunThenCleanup`, a `CleanupErrors` sequence, and the description of an attachment and of a cycle.
