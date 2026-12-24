description: When a database throws a transaction away and the program handles the error, Dataphor used to complain that no transaction was ever in progress, or report success although nothing was stored. It now reports the failure that actually lost the transaction; this is the review of that change.
prereq:
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/LostTransactionTest.cs, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/when-a-device-statement-fails.md, docs/migration-notes/devices-and-connections/the-postgresql-device.md, tools/docs-migration-notes/pages.tsv, docs/users-guide/dataphor-service.md, AGENTS.md
difficulty: medium
repro: verified
----
Split out of `bug-a-nested-transaction-is-not-reflected-at-the-database`, which waits on this ticket.

## What changed for an application

A "call" below is one statement or expression crossing the engine's interface. Calls nest: `Execute('...')` inside a D4 block is one inside another, and the engine makes nested calls of its own to log and validate deferred checks.

| Program | Before | Now |
|---|---|---|
| Handles the error inside `try ... commit;`, or ends its own transaction afterwards | 106117, *No transaction in progress for this process.* | 114112, *Transaction failure on device "..."*, with the server's error under it |
| Handles the error in a plain statement | reported success, nothing stored | 114112 |
| Handles it, then calls `Execute('...')` | the loss was forgotten | 114112 |
| The client commits or rolls back straight after the statement that lost its transaction | 106117 | 114112 |
| Implicit transactions off, begins a new transaction in the handler and retries | works | works |
| Commits with nothing begun | 106117 | 106117 |

No error code is new, and no D4 semantics or operator signature changed.

## How it works

- `DeviceSession.WrapException` hands the `DeviceException` it builds to the process through the new internal `ServerProcess.SetStopError(Exception)`. The public `StopError` property is kept.
- `EndTransactionalCall` acts on the stop error: it records the failure as the reason the transaction was lost, rolls every level back and clears the flag. At the end of the outermost call, if that call raised nothing itself and had a transaction when it began, it raises the reason.
- `CheckInTransaction` raises the recorded reason where there is one, and 106117 otherwise.
- `BeginTransactionalCall` clears the flag and the reason only for the outermost call. A begin at level 0 clears the reason too, unless it is inside an outermost call that had a transaction when it began.

## Where this departs from the ticket's design, and why

The design as written passed 13 of the fixture's 16 cases. These are the places to look at hardest.

- **Only a call that itself met a failure acts on the stop error** (`_stopErrorCallDepth`). As designed, the end of any nested call acted on it. A handler that logged through `Execute` before its own `RollbackTransaction()` then had its transaction rolled back under it, and a deferred check produced a false foreign-key error. The depth is recorded every time the flag is set, not only the first: with the first only, SQL Server corpus checks 1001 and 1003 recorded no result.
- **A commit inside a call is refused while a loss is pending** (`InternalPrepareTransaction`). This follows from the point above: the levels can still be open when the program commits.
- **The first failure is the one kept.** A SQL device session goes on calling every later error a transaction failure until its next transaction begins, so a later one is a consequence.
- **A begin at level 0 also clears a stop error still pending**, because the program has ended those transactions itself.
- **When a call reports the loss, levels still open are rolled back** rather than committed.

## Tests added

`tests/DAE.Server.Tests/LostTransactionTest.cs`, 16 cases, no database server: a memory device that reports a lost transaction when a row with a negative ID is inserted. Most run twice, with the loss met directly in the block and through `Execute`. An earlier 14-case version run on the unmodified engine failed 12; the two that passed were the retries, which already worked.

| Test | Verifies |
|---|---|
| `ALossHandledInsideTryCommitIsWhatTheStatementReports` | 114112 and not 106117; nothing stored |
| `ALossHandledInAPlainStatementFailsTheStatement` | the statement raises rather than succeeding |
| `ACallAfterTheHandlerDoesNotHideTheLoss` | an `Execute` after the handler does not hide it |
| `ADeferredCheckAroundTheLossDoesNotHideIt` | nor do the engine's own nested calls, and no false constraint error appears |
| `TheFirstFailureIsTheOneReported` | the first of two losses is reported |
| `ALossOfTheClientsTransactionIsReportedByTheStatementAndByTheCommit` | both report it, and the client's next transaction works |
| `AProgramThatRetriesItsOwnTransactionSucceeds` | the retry with implicit transactions off, including a handler that logs before it rolls back |
| `TheCommitOfAProgramsOwnLostTransactionReportsTheLoss` | the program's own outermost commit reports it |
| `ACommitWithNothingBegunStillSaysSo` | 106117 is kept, even just after a loss |

## Existing tests changed

Both are worth a sceptical read, because each makes a run green that this change had made red.

- `DeviceCoverageCorpus.RunEachCheck` counted any error a check's statement raised as one that escaped the corpus's own error handling, and the fixtures fail on those. It no longer counts one that carries 114112: the corpus did handle the failure and record it, and the engine then reports the statement. A check whose record is lost still fails the run as unrecorded.
- The 104-check failure family in `LivePGSQLDeviceTest` matched *No transaction in progress for this process*. It now matches the transaction failure at the corpus's own enclosing commit. Measured: 104 checks match, the same number. A looser pattern also matched checks 1001 and 1003, which are not of this family.

## What was run

All on the final code, Debug, after `dotnet build Dataphor.slnx` (0 errors) unless the table says otherwise.

| Filter | Result |
|---|---|
| `FullyQualifiedName~` each of `LostTransactionTest`, `TransactionBeginTest`, `PartialCommitTest`, `ConnectionTransactionLevelTest`, `ImplicitTransactionSwitchTest`, `ApplicationTransactionTest` | 43 passed |
| `FullyQualifiedName~LivePGSQLDeviceTest`, PostgreSQL 16.2 | 23 passed, 1 skipped (the corpus roll-up); 936 checks, 167 failed, the recorded figure |
| `FullyQualifiedName~.LiveDeviceTest` or `Name~Transaction.Atomicity`, SQL Server 2016 LocalDB | 26 passed, 4 skipped; 962 checks, 63 failed, the recorded figure |
| `MSSQLVersionMatrixTest`, SQL Server 2016 LocalDB | 10 passed; run before the last edits, which changed no engine code, only documentation and the live test files |
| `Name=Transaction.Atomicity.TestDAE`, `LibraryDropTransactionTest`, `FailedRegistrationCleanupTest`, `~RollbackTest` | 21 passed; run at the same point as the row above |

`check_notes.py`, `check_size.py`, `check_links.py` with the workflow's options, `check_quotes.py` and `check_paths.py` report no errors. `check_d4.py` was not run; no D4 example was added or changed. The other `Transaction.*` coverage scripts, the client/server fixtures and a Release build were not run.

## Documentation

A migration note is on `when-a-device-statement-fails.md`, with its line in `pages.tsv`. The PostgreSQL device's migration note, the user's guide (`dataphor-service.md`) and the root `AGENTS.md` said that a commit after a lost transaction raises *No transaction in progress*; all three are corrected, and the edited note has its new key in `pages.tsv`. No architecture page was added: `sessions-processes-plans.md`, which owns the subject, measured 1,491 of its 1,500 words, so the rules are in comments at the code.

## Known gaps

- **Work done after the loss is still stored by itself**, outside any transaction. That is `bug-work-after-a-lost-transaction-is-stored-on-its-own`. The device corpus records its results that way, so I added a note there: refusing such work will need a change to the corpus runner.
- **An extension that sets `StopError` through the public property gives no cause**, so that case still ends in 106117 or in silence, as before.
- **A client that runs another statement between the loss and its commit gets 106117**, because the next outermost call clears the reason. The statement that lost the transaction has reported it by then, unless it failed with an error of its own.
- **A call that fails later with an error of its own reports that error**, not the loss.
- **A deferred event handler run by the client's own `CommitTransaction()`** runs outside any call, so an `Execute` inside it still clears the flag. This is from reading the code; it was not reproduced.
- **The connection-failure path (114111) is untested.** It takes the same route, but no shipped device overrides `IsConnectionFailure`.
- **On SQL Server a loss can be noticed late.** In `LiveDeviceTest`'s doomed-transaction case the failing read is not recognised as a loss when it happens, so 114112 has the text of 127125, the refused commit, under it rather than the conversion error. The twelve corpus checks that end in *Cannot drop the table '...TestTable'* still have that as their innermost message.
