description: When a database throws a transaction away and the program handles the error, Dataphor used to complain that no transaction was ever in progress, or report success although nothing was stored. It now reports the failure that actually lost the transaction.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerTransaction.cs, src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/LostTransactionTest.cs, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/when-a-device-statement-fails.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
Split out of `bug-a-nested-transaction-is-not-reflected-at-the-database`, which waited on this ticket. The implement stage is commit `ticket(implement): bug-a-lost-transaction-is-reported-as-no-transaction`.

## What changed for an application

| Program | Before | Now |
|---|---|---|
| Handles the error inside `try ... commit;`, or ends its own transaction afterwards | 106117, *No transaction in progress for this process.* | 114112, *Transaction failure on device "..."*, with the server's error under it |
| Handles the error in a plain statement, with or without an `Execute('...')` after it | reported success, nothing stored | 114112 |
| The client commits or rolls back straight after the statement that lost its transaction | 106117 | 114112 |
| Implicit transactions off, and the lost transaction is ended some statements later | 106117 | 114112, until another transaction is begun |
| A deferred event handler loses the transaction during a client's commit, and handles the error | the commit reported success, or failed with *Collection was modified* | 114112 |
| Implicit transactions off, begins a new transaction in the handler and retries | works | works |
| Commits with nothing begun | 106117 | 106117 |

No error code is new, and no D4 semantics or operator signature changed.

## How it works

- `DeviceSession.WrapException` hands the failure to `ServerProcess.SetStopError`. The end of the call that met it rolls every level back and records the failure as the reason the transaction was lost.
- The outermost call raises that reason if it raised nothing itself and had a transaction to answer for: one it began with, or one its program began and left open.
- `CheckInTransaction` raises the reason in place of 106117. The reason is kept until another transaction is begun.
- A prepare or commit is refused while a loss is pending. This is checked before the deferred handlers and checks run, and again after them.
- A prepare or commit the client makes now counts as a call (`RunAsTransactionalCall`), so an `Execute` in a deferred handler no longer makes the engine forget the loss.

## Review findings

**Checked:** the implement diff before the handoff; every path that sets, clears or acts on the stop error, at call depth 0, 1 and nested; the commit's deferred handlers and constraint checks; rethrowing one stored exception several times (`AttachCleanupFailure` skips an exception attached to itself); the two existing tests the implement stage changed; the migration note, the user's guide, `AGENTS.md` and the architecture page.

**Found and fixed here.** All three were reproduced with a temporary fixture before the fix.

- **A client's commit reported success over a lost transaction** when a deferred event handler met the loss directly and handled it. The handoff listed a narrower form of this as an unreproduced gap. The refusal to commit applied only inside a call, and a client's commit was not one.
- **The same commit, and a plain statement, failed with *Collection was modified*** when the handler met the loss through `Execute`. The rollback disposed the list of handlers while it was being run. `InvokeDeferredHandlers` now checks after each handler.
- **A program that left its own transaction open was not told of the loss**, with implicit transactions off. The statement succeeded, and the commit a few statements later said 106117. Where the program met the loss directly, the statement now fails. In both forms the later commit reports the loss.

**Tests:** four cases added to `LostTransactionTest`, for those three defects. None were cut: the existing 16 each cover a different path. The two changed tests hold up. The corpus runner still fails a run with an unrecorded check, and the live figures are unchanged.

**Filed:** no new ticket. One arm was added to `bug-work-after-a-lost-transaction-is-stored-on-its-own`: a client that ignores 114112 from its commit and commits again. It breaks the same rule that ticket introduces. It comes from reading the code and was not reproduced.

**Tripwires:** none. Nothing found was conditional on a future change.

**Left as it is:**

- With implicit transactions off, a program that loses its transaction inside an `Execute`, handles the error and leaves the transaction open still sees that statement succeed; its commit reports the loss. The engine cannot tell this program from one that cleaned up on purpose with `while TransactionCount() > 0 do RollbackTransaction();`, and failing that one would be wrong.
- With implicit transactions on, a client that runs another statement between the loss and its commit still gets 106117, because that statement begins a transaction. The statement that lost the transaction has reported it by then.
- An extension that sets the public `StopError` property gives no cause, so 106117 or silence remains there.
- The connection-failure path (114111) takes the same route and is untested, because no shipped device overrides `IsConnectionFailure`.

## What was run

Debug, once, on the final code, after `dotnet build Dataphor.slnx` (0 errors). The five groups ran at the same time.

| Group | Why | Result |
|---|---|---|
| `LostTransactionTest`, `TransactionBeginTest`, `PartialCommitTest`, `ConnectionTransactionLevelTest`, `ImplicitTransactionSwitchTest`, `ApplicationTransactionTest`, `LibraryDropTransactionTest`, `FailedRegistrationCleanupTest`, `~RollbackTest`, `CatalogRollbackSnapshotTest`, `DeferredDeviceStopTest` | transactions, rollback and deferred work | 172 passed |
| `RemoteValidateTest`, `RemoteEventHandlerCacheTest`, `RemoteProposalStalenessTest`, `~ServerLink`, `CursorTest`, `OutOfProcessProtocolTest` | client calls, cursors and server links | 46 passed |
| Coverage scripts: `Transaction.*`, application and distributed transactions, constraints, event handlers, cursors, exceptions | the engine areas the diff touches | 16 passed, 5 skipped |
| `LivePGSQLDeviceTest`, `PGSQLStoreContractTests`, PostgreSQL 16 | a real server that loses transactions | 38 passed, 1 skipped (the corpus roll-up); 167 of 936 checks failed, the recorded figure |
| `LiveDeviceTest`, `Transaction.Atomicity.*`, `MSSQLVersionMatrixTest`, SQL Server 2016 LocalDB | the same, on SQL Server | 36 passed, 4 skipped; 63 of 962 checks failed, the recorded figure |

`check_notes.py`, `check_size.py`, `check_quotes.py`, `check_paths.py` and `check_links.py` report no errors. A Release build and the full suite were left to CI.
