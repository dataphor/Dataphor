description: When the server tears down a process, plan or transaction and several cleanup steps fail, it currently reports only the last failure and throws the rest away, without their stack traces. Report the first failure with its stack and keep the later ones attached to it.
prereq: keep-the-first-error-when-cleanup-fails-too
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerTransaction.cs, src/engine/DAE/Server/ServerScript.cs
----
Second of three tickets split from `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it`. It uses the primitive `keep-the-first-error-when-cleanup-fails-too` adds to Base: `ExceptionUtility.AttachCleanupFailure`, the `CleanupErrors` sequence collector, and the rule written in `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md`. The first failure is reported, every later one is attached to it, every step still runs, and a rethrow keeps the stack.

## What is wrong today

The engine's own teardown loops record a failure in a local `exception`, overwrite it on each new failure, and finish with `throw exception;`. That reports the **last** failure, drops every earlier one, and resets the stack trace to the `throw` line. Sites (line numbers measured 2026-12-18 with `grep -n "throw exception;"` and `grep -n "exception = E;"`):

- `ServerProcess.UnpreparePlans` (`src/engine/DAE/Server/ServerProcess.cs`, ~line 444)
- `ServerProcess.UnprepareScripts` (~line 474)
- `ServerProcess.InternalRollbackTransaction`, the rollback of each remote session, device session and the catalog device session, and each `AfterCatalogRollback` (~lines 1911-1974). Each failure is already logged through `Server.LogError`. Keep that.
- `ServerScript.UnprepareBatches` (`src/engine/DAE/Server/ServerScript.cs`, ~line 61)
- `ServerTransactions.UnprepareDeferredConstraintChecks` (`src/engine/DAE/Server/ServerTransaction.cs`, ~line 312)

Two plain rethrows lose the stack the same way:

- `ServerTransaction.cs` ~line 205: `throw exception;` inside the `catch (Exception exception)` of the nested-commit path. Make it `throw;`. That is legal there because the statement is in the catch block itself, after the inner try.
- `ServerProcess.EndTransactionalCall` (~line 2500): `throw commitException;`. It is caught by the enclosing `catch (Exception E)` and rethrown with `throw;`, which keeps the stack the inner `throw` gave it, so the commit's original stack is already gone. Use `ExceptionDispatchInfo.Throw(commitException)`.

`ServerProcess.InternalDispose` (~lines 109-283) has the same defect in another form: about a dozen nested `try`/`finally` blocks, one per teardown step (leave the application transaction, roll back open transactions, unprepare deferred constraint checks, close plan cursors, close process cursors, close and dispose device sessions, close and dispose remote sessions, dispose transactions, stop the process program, deallocate the process-local stack, unprepare and dispose scripts, unprepare and dispose plans, then the outer `finally` that nulls the fields and calls `base.Dispose`). If an early step throws (say the rollback) and a later step throws too (say `UnpreparePlans`), the later one replaces the earlier, and the caller of `StopProcess` sees a plan error instead of the rollback failure.

## The change

- Each loop above: replace the local `exception` with a `CleanupErrors`. Record each failure with `Add`, and replace `if (exception != null) throw exception;` with `ThrowIfAny()`. Do not change the loop structure. In particular, `UnprepareDeferredConstraintChecks`'s `while`/`foreach`/`break` stays as it is.
- `InternalDispose`: flatten the nest into one `CleanupErrors` run of the same steps **in the same order**, each as `errors.Run(() => ...)`. A step that today is `try { X } finally { Y }` becomes two steps, X then Y. The outer `finally`'s field nulling stays as plain statements (none can throw). `base.Dispose(disposing)` is the last step, because it fires `Disposed`, which disowns the process from its session's collection and must run whatever failed. `ThrowIfAny()` goes last.
- `_disposed = true` is set today only when every step inside the outer `try` completed without throwing, because a throw skips it. Keep that: set it only when `errors.Exception == null` at the point where it stands today (after the plans step).
- The lock: `Dispose` keeps `lock (_syncHandle) InternalDispose(disposing);` unchanged. The long `NOTE:` above it is about lock order, not error handling, and stays.

## Decided out of scope

- **`EndTransactionalCall`'s and the nested commit's `RollbackError` wrap.** When a failed call's implicit rollback also fails, the engine throws `ServerException(RollbackError, original, rollbackError.ToString())`. The original error is not lost: it is the `InnerException`. Replacing the wrap with an attachment would change the error code an application sees, and error codes are a compatibility surface. Leave it. Replace the `// TODO: Should this actually attach the rollback exception ...` comment in `EndTransactionalCall` with an accepted-tradeoff `NOTE:`: the original stays reachable as the inner exception, the code is kept because applications see it, and the condition to revisit is a ticket that approves changing that error code.
- **The engine API's `throw WrapException(E);`** (121 sites) also resets the stack. It is a different rule (stack preservation at every API boundary, with nothing replaced) and is filed as `debt-engine-api-calls-reset-the-stack-of-the-error-they-pass-on` in `backlog/`.
- **`StopProcess` raising its failure at all.** Kept. See the decision in `keep-the-first-error-when-cleanup-fails-too`.

## Edge cases & interactions

- **Step order and "every step runs".** The nested `finally` chain guarantees today that every step runs whatever an earlier one threw. The flattened version must keep that guarantee and the order exactly. Verify by inspection, step by step against the old nest; list the order in the handoff.
- **`InternalRollbackTransaction` pops its level in a `finally`** (`_transactions.EndTransaction(false)`) whether or not it throws, so the `while (InTransaction) RollbackTransaction();` loop in `InternalDispose` terminates even when a rollback fails. Changing how failures are collected must not change that. Verify by inspection.
- **The deadlock note at `Dispose`.** `base.Dispose` must still run under the process latch, as today. Verify by inspection.
- **A step that disposes a collection (`_deviceSessions.Dispose()`) and then nulls the field.** Keep the null assignment in the same step, after the dispose, as today. A later step must not see a disposed-but-not-null field. Verify by inspection.
- **Behaviour change visible to a caller:** only when two or more cleanup steps fail, which no known path reaches today. The first failure is now reported where the last was. The migration-notes entry `keep-the-first-error-when-cleanup-fails-too` adds already covers this ("the engine's own cleanup loops report their first failure rather than their last"). Confirm that the entry's wording still matches what this ticket did.

## Tests

No new test. Every changed branch needs two cleanup steps to fail, and nothing in the engine can be made to fail that way without injecting a failure into a module this repository owns, which the testing rules forbid. The primitive's semantics are pinned by `CleanupFailureTest` (from the prereq). This ticket is verified by inspection and by the existing fixtures that drive process teardown and transactions, run after `dotnet build Dataphor.slnx`:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~TransactionBeginTest|FullyQualifiedName~ConnectionTransactionLevelTest|FullyQualifiedName~ImplicitTransactionSwitchTest|FullyQualifiedName~ApplicationTransactionTest|FullyQualifiedName~AbandonedSessionCleanupTest|FullyQualifiedName~DeferredDeviceStopTest|FullyQualifiedName~LibraryDropTransactionTest|Name~Transaction."
```

Name the filter in the handoff.

## TODO

- Convert the five collector loops to `CleanupErrors`.
- Fix the two rethrows (`throw;` at ServerTransaction ~205, `ExceptionDispatchInfo.Throw` for `commitException`).
- Flatten `ServerProcess.InternalDispose` into one ordered `CleanupErrors` run, keeping `_disposed`, the field nulling and `base.Dispose` semantics.
- Replace the `TODO` in `EndTransactionalCall` with the accepted-tradeoff `NOTE:`.
- Preserve each file's tabs, CRLF and byte-order-mark state.
- Build, run the filter above, and confirm the migration-notes entry's wording.
