description: Add one shared way to run work and then clean up after it, so that when both fail, the error that explains the failure is the one reported and the cleanup's error is shown beneath it instead of replacing it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Base/ExceptionUtility.cs, src/hosts/Cli/Program.cs, tests/Common.Tests/CleanupFailureTest.cs, docs/architecture/how-an-error-is-reported.md, docs/README.md, docs/migration-notes/extensions-platform.md
----
First of three tickets split from `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it` (GitHub issue #104; pull request #105 fixed that issue's own trigger and left this out). This one adds the rule and the primitive. `the-engine-keeps-the-first-error-when-its-own-cleanup-fails` applies it inside the engine. `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it` applies it where a caller stops a process.

## The defect class

C# gives `try { work } finally { cleanup }` one exception. If `work` throws and `cleanup` throws too, the cleanup's exception replaces the work's. The caller then sees an error about the cleanup ("Object "<library>" not found" in #104) and loses the one that explains the failure. The same thing happens in a `catch { cleanup; throw; }` block, and in the engine's loops that run several cleanup steps, remember only the last failure, and rethrow it with `throw exception;`. That rethrow also throws away the exception's original stack.

## Decision: the rule belongs to the callers, with one helper they all use

The plan ticket weighed two places for the rule:

- **The seam.** `ServerSession.StopProcess` / `ServerProcess.Dispose` would never raise a cleanup failure and would log it instead. Rejected. Only the caller knows whether an error is already in flight. When nothing is in flight, the stop's failure is the only report the caller gets (for example, that rolling back the transaction a script left open failed), and logging it instead would hide that error from a caller who ran into no other problem. It would also change what a client sees over the wire from `StopProcess` and only cover the in-process engine. A client's own `StopProcess` can still fail in transport.
- **The callers, through one shared helper in `Alphora.Dataphor` (`src/engine/Base`).** Chosen. Every assembly that stops a process references Base.

The rule:

- Work fails, cleanup succeeds: the work's error propagates unchanged, with its stack (`throw;`).
- Work fails, cleanup fails: the work's error propagates. The cleanup's error is **attached** to it as a secondary failure and, where the caller supplies one, handed to a report callback (engine sites pass the server log). It never propagates and is never dropped.
- Work succeeds, cleanup fails: the cleanup's error propagates, **exactly as today**. It is the only error.
- A run of several cleanup steps keeps the **first** failure as the one reported and attaches each later one to it in order. Every step still runs.

Wrapping both in an `AggregateException` was rejected: it changes the exception type and the error code a caller sees, and callers catch by type and code.

## The API (Base, namespace `Alphora.Dataphor`, in `ExceptionUtility.cs`)

Add to the existing `ExceptionUtility` class:

```csharp
/// Runs work, then cleanup however work ended. If both fail, work's exception propagates with cleanup's attached.
public static void RunThenCleanup(Action work, Action cleanup, Action<Exception> reportCleanupFailure = null);
public static T RunThenCleanup<T>(Func<T> work, Action cleanup, Action<Exception> reportCleanupFailure = null);

/// For a catch block that cleans up and rethrows: runs cleanup, and attaches (and reports) any failure to `failure`. Never throws.
public static void CleanupAfterFailure(Exception failure, Action cleanup, Action<Exception> reportCleanupFailure = null);

/// Records cleanupFailure on failure as secondary. Never throws.
public static void AttachCleanupFailure(Exception failure, Exception cleanupFailure);

/// The cleanup failures recorded on exception, oldest first; empty when none.
public static IReadOnlyList<Exception> GetCleanupFailures(Exception exception);
```

Add a new public class beside it, `CleanupErrors`, for a sequence of cleanup steps that must all run:

```csharp
public sealed class CleanupErrors
{
    public void Run(Action step);          // runs step; a failure is recorded, not thrown
    public void Add(Exception exception);  // first recorded becomes Exception; later ones are attached to it
    public Exception Exception { get; }    // null when nothing failed
    public void ThrowIfAny();              // ExceptionDispatchInfo.Throw(Exception), so the stack is kept
}
```

`RunThenCleanup` is `try { result = work(); } catch (Exception failure) { CleanupAfterFailure(failure, cleanup, report); throw; } cleanup(); return result;`. `throw;` inside the catch is what keeps the work's stack. Write it that way, not with a `finally`, because a `finally` cannot see which exception is in flight.

The attachment is stored in `Exception.Data` under one constant key (for example `"Alphora.Dataphor.CleanupFailures"`), with a `List<Exception>` as its value. It is in-process only: the WCF fault contract has no field for it and must not gain one (contract shapes are a compatibility surface), so an error that crosses the wire arrives without its attachments. That is why engine-side callers also pass the server log as `reportCleanupFailure`.

## Where the attachment is shown

- `ExceptionUtility.DetailedDescription`: after each level's text, for each attached failure, a `---- While cleaning up afterwards ----` heading followed by that failure's own detailed description. This one change reaches every place that shows details: the Windows client's exception dialog and error list, Dataphoria's exception form, `System.Diagnostics.GetDetailedErrorDescription`, the server log (`Engine.LogError`) and a failed library registration's recorded reason. `docs/architecture/how-an-error-is-reported.md` lists them.
- `BriefDescription`: unchanged. It is the short form, and the provider's command errors embed it in a message.
- `Failure.Describe` in `src/hosts/Cli/Program.cs`, the CLI's own message-chain printer: after the chain, one line per attached failure, `  while cleaning up afterwards: <message>`. Read the attachments from every level of the chain, not only the outermost. The engine wraps (`ServerSession.WrapException` returns the same object, but other wrappers put the original in `InnerException`).

## Edge cases & interactions

- **The helpers must never throw.** `AttachCleanupFailure` and `CleanupAfterFailure` run while an error is already in flight, so a throw from them would cause the same defect they exist to fix. If `Data` is read-only or rejects the value (a subclass can override `Data`), or the key holds something that is not a `List<Exception>`, fall back to `System.Diagnostics.Trace.WriteLine` of the cleanup failure's detailed description. A report callback that throws is caught the same way. Verify by inspection.
- **Self-attachment and cycles.** If the cleanup throws the very exception that is in flight (a cleanup that rethrows a stored error can do this), do not attach it to itself. `DetailedDescription` and `Failure.Describe` must not loop forever on a cycle (A attached to B attached to A): keep a visited set. Covered by one test case (below).
- **Success path unchanged.** Work succeeds and cleanup throws: the cleanup's exception propagates as the same object, not wrapped. This is the most important branch to get right, because every caller with no in-flight error depends on it. Test.
- **`out` parameters.** A lambda cannot capture an `out` parameter. Callers with one assign a local inside the lambda and copy it out afterwards. This is the next tickets' concern, noted here so the API is not bent to fit it.
- **`DataphorException(Exception)` copy constructors** flatten an exception into a new one and do not carry `Data`. Attachments on an exception that gets flattened that way are lost. Accepted. Add a one-line `NOTE:` at `AttachCleanupFailure` saying so, with the revisit condition: if a lost attachment is ever reported, have the copy constructor carry the key over.
- **Thread safety.** Attachments are added on the thread that caught the failure. No locking. Verify by inspection.

## Tests (project rule: the new behaviour gets a characterization test)

One new fixture, `tests/Common.Tests/CleanupFailureTest.cs` (Common.Tests already references Base). It needs no server. One case per branch:

- work throws, cleanup throws → the work's exception object propagates, its `StackTrace` still names the work's method, and `GetCleanupFailures` returns exactly the cleanup's exception;
- work succeeds, cleanup throws → the cleanup's exception object propagates and nothing is attached;
- work throws, cleanup succeeds → the work's exception propagates with nothing attached;
- `CleanupErrors` over three steps where the first and third throw → all three ran, `ThrowIfAny` throws the first, and the third is attached to it;
- `DetailedDescription` of an exception with an attachment contains the heading and the attached message, and returns for a two-exception attachment cycle.

The CLI's `Failure.Describe` is `internal` and the repository has no `InternalsVisibleTo`. Verify it by inspection. Do not add a test project reference or an `InternalsVisibleTo` for it.

## Documentation

`docs/architecture/how-an-error-is-reported.md` is at 1,491 of its 1,500 words (`wc -w`, 2026-12-18), so the new text cannot go on it as it stands. Split it in the hierarchy's usual shape: keep the page as the parent and create the folder `docs/architecture/how-an-error-is-reported/`. Move one existing section (*The source text* is the largest and self-contained) to a child page there, and add a second child page, `when-cleanup-fails-too.md`, stating the rule above, the API, where an attachment is shown, and that it does not cross the wire. Link both from the parent and from `docs/README.md` under the parent's entry (the index-coverage check requires it). Run `python tools/docs-size-check/check_size.py` and the link check command from `.github/workflows/docs.yml`.

## Migration note

Add one entry to `docs/migration-notes/extensions-platform.md` (the page that already records `PathUtility` additions in assembly `Alphora.Dataphor`). The entry covers the new public members, and the behaviour change an extension or application could notice: when an operation and its cleanup both fail, the operation's error is now the one raised, and the engine's own cleanup loops report their first failure rather than their last. `Look for`: `nothing literal - an extension or D4 handler that matched on the text of an error raised while a process, plan or transaction was being cleaned up after another failure`. Run `python tools/docs-migration-notes/check_notes.py`.

## TODO

- Add the five `ExceptionUtility` members and the `CleanupErrors` class in `src/engine/Base/ExceptionUtility.cs` (preserve the file's tabs, CRLF and byte-order-mark state).
- Extend `DetailedDescription` to print attachments at every level, with a visited set.
- Extend `Failure.Describe` in `src/hosts/Cli/Program.cs` the same way.
- Write `tests/Common.Tests/CleanupFailureTest.cs` with the five cases.
- Split `how-an-error-is-reported.md` and add `when-cleanup-fails-too.md`, link both from the parent and `docs/README.md`, and run the size and link checks.
- Add the migration-notes entry and run its checker.
- `dotnet build Dataphor.slnx`, then `dotnet test tests/Common.Tests --no-build --filter FullyQualifiedName~CleanupFailureTest`. Name the filter in the handoff.
