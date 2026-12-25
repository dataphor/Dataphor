description: When a database threw a transaction away partway through a program and the program handled the error, whatever it wrote next was saved permanently by itself, although the program was told that everything had been rolled back. That work is now refused, with the error that lost the transaction.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerTransaction.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Connection/SQLConnection.cs, src/engine/DAE/Connection/SQLCommand.cs, src/engine/Server/Connection/MSSQLConnection.cs, src/engine/Server/Connection/MSSQLServerCursor.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLDeviceCursor.cs, tests/DAE.Server.Tests/LostTransactionTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/MSSQLDiscardedTransactionTest.cs, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, docs/architecture/devices/nested-transactions.md, docs/migration-notes/devices-and-connections/when-a-device-statement-fails.md
difficulty: hard
severity: wrong-result
likelihood: unusual
repro: verified
----
## The defect

`A` and `C` are tables on a SQL Server device, and `C` holds one row whose `S` is `'abc'`.

```
begin
	insert table { row { 1 ID } } into A;
	try
		Execute('if Count(C where ToInteger(S) > 0) < 0 then raise Error("unreachable");');
	except on E : Error do var LX : Integer := 1; end;
	insert table { row { 2 ID } } into A;
end;
```

The statement failed with 114112, *Transaction failure on device "..."*, and `A` then held row 2. There were three causes: the engine admitted work after it had rolled a lost transaction back; the SQL Server device did not notice a loss that a fetch met, because the client library sets its flag for that only when the reader is disposed; and `SQLQuery` replaced the server's error with a null reference and never told the engine of a loss.

## The rule now

Once a device reports that the transaction is lost, all device work, reads included, is refused with the failure that lost it (114112, with the server's error under it) until one of these:

- the outermost level has been rolled back by the program or the client itself;
- a program that began the lost transaction itself begins another (implicit transactions off);
- the outermost call has ended. The next statement starts afresh.

A rollback is never refused, and neither is a begin. No error code is new.

## What changed

- **Engine.** `ServerTransaction.LossCause`, on the outermost level, holds the loss while that level is open, so it survives into the client's next call. `ServerProcess._callLossCause` holds it for the rest of a call whose levels were already rolled back. `CheckNotHalfCommitted` is renamed `CheckTransactionAcceptsWork` and asks for both, after its own test, so 106213 keeps precedence.
- **SQL devices.** `SQLDeviceSession.RequestConnection` asks the same check, which covers `SQLExecute`, `SQLQuery`, deferred column reads and the public `Connection` property. `FetchNext` asks the connection for a loss again after it has released the failed cursor. `SQLQuery` passes its failures through `WrapException`.
- **Connections.** `SQLConnection.IsTransactionDiscarded` is a new protected virtual, false unless overridden; `MSSQLConnection` overrides it. `SQLCommand.Execute` and `Open` refuse with 127125 when it is true. That is the backstop for a loss nobody noticed, and the only protection the SQL Server catalog store has, since no device session is above it.
- **Device corpus driver.** `TestDevice` handles the device error and then writes its result row, which is now refused, so `DeviceCoverageCorpus` takes the verdict of a check that recorded nothing from the 114112 its statement raised. A check that recorded nothing and raised nothing still fails the run. The corpus itself is not edited.
- **Documentation.** `nested-transactions.md` (*When the transaction is lost anyway*), a migration note *Work after a lost transaction is refused* with its line in `pages.tsv`, K41 and K54 in `known-defects.md`, the case counts and the new fixture in `AGENTS.md`, and the message quoted in the plan ticket `device-corpus-expectations-the-engine-contradicts`.

## Where it differs from the prototype in the implement ticket

Each of these is a decision of the implement stage, so look at them first.

- **Levels begun after a loss are rolled back when the outermost call ends.** The ticket asked for one case to be checked: a client's transaction is lost in an `Execute` and the handler calls `BeginTransaction()` without ending it. That level did stay open on the process. It is now rolled back in `EndTransactionalCall`, and in `RunAsTransactionalCall` for a client's commit that runs deferred handlers.
- **Deferred handlers stop at the first one that lost the transaction.** `InvokeDeferredHandlers` asks the check after each handler. `CheckInTransaction` alone was satisfied by a transaction the handler had begun since.
- **A browse cursor is left out of the second question in `FetchNext`.** It reads on a connection of its own, so what it lost was not the program's transaction. The prototype would have cost the program its transaction there.
- **A missing `@retval` counts as a closed cursor only during teardown.** While reading, it still raises 127122. The prototype treated it as the end of the data, which would shorten a result without an error.
- **`_callLossCause` is cleared where the outermost call ends**, so the check needs no test of the call depth.
- **`SQLQuery` takes its connection before it creates its result table**, so a refusal there leaves no table behind.
- **The rollback loop after a loss is bounded.** `RollbackLostLevels` replaces a `while` loop that would not have ended had a rollback kept failing without removing its level.

## Tests added, and what each verifies

`LostTransactionTest` (no database server):

- `WorkAfterALossIsRefused`, 5 cases: a write after a loss met directly; and after a loss met in an `Execute`, a write, a write in another `Execute`, a write in a transaction the handler begins, and a read.
- `AProgramThatLostItsOwnTransactionMustBeginAnother`, 2 cases: with implicit transactions off, no work until another transaction is begun; the next statement works.
- `AClientsLostTransactionCanOnlyBeRolledBack`: the client's second commit and a later statement are refused with 114112, and the rollback works.
- `ATransactionBegunAfterTheClientsWasLostDoesNotOutliveTheStatement` and `ATransactionADeferredHandlerBeginsAfterTheLossDoesNotOutliveTheCommit`: the two paths that roll back levels begun after a loss.

`LiveDeviceTest` (SQL Server):

- `AWriteAfterADoomedTransactionIsRefused`, 4 cases: a write through D4 or `SQLExecute`, with the loss met directly or in an `Execute`.
- `ADirectQueryThatDoomsItsTransactionReportsTheServersError`, 2 cases: a loss met in `SQLQuery` reports *Conversion failed*, and nothing written after it is stored.
- `ADoomedBrowseCursorDoesNotCostTheProgramItsTransaction`: the browse cursor exception above.

`MSSQLDiscardedTransactionTest`, new fixture, 2 cases (SQL Server): the connection class alone refuses a statement after a loss, executed or opened, and stores nothing.

Two existing things changed in tests. `AProgramThatRetriesItsOwnTransactionSucceeds` wrote to a table inside the lost transaction in its direct case, which is what the rule refuses; its nested call now touches no device, as the implement ticket directed. The first known-failure family of `LiveDeviceTest` matches the server's own three wordings instead of *The server has discarded this transaction*, and the family for checks 1001 and 1003 was narrowed so that the two stay distinct.

**Seen to fail without the fix.** On unmodified product code, all 9 `LostTransactionTest` cases written by then failed, and so did the 6 `AWriteAfter...` and `ADirectQuery...` cases. The other four tests were checked by taking the code they cover out: removing the browse exception, both `SQLCommand` checks and the sweep in `RunAsTransactionalCall` gave exactly 4 failures (the browse case, the deferred-handler case and both `MSSQLDiscardedTransactionTest` cases). Removing the check in `InvokeDeferredHandlers` fails the deferred-handler case.

## What was run

Debug, by filter, against SQL Server 2016 LocalDB and PostgreSQL 16.2. The build has no errors.

| Filter (each name as `FullyQualifiedName~`) | Result |
|---|---|
| `LostTransactionTest`, `TransactionBeginTest`, `PartialCommitTest`, `ConnectionTransactionLevelTest`, `ImplicitTransactionSwitchTest`, `FailedRegistrationCleanupTest`, `RolledBackDropTest`, `DeferredDeviceStopTest`, `SQLiteStoreContractTests`, `ApplicationTransactionTest` | 82 passed |
| `DeviceTranslationGoldenTests`, `Name~Transaction.`, `CatalogRollbackSnapshotTest`, `DeviceShutdownTest` | 145 passed, 4 skipped |
| `LiveDeviceTest`, `MSSQLStoreContractTests`, `MSSQLTextParameterTest`, `MSSQLBinaryParameterTest`, `MSSQLSpatialColumnReadTest` | 57 passed, 1 skipped (the corpus roll-up, which reports as a warning) |
| `LivePGSQLDeviceTest`, `PGSQLStatementSavepointTest`, `PGSQLStoreContractTests` | 64 passed, 1 skipped (the corpus roll-up) |
| Last, on the final build: `LostTransactionTest`, `PartialCommitTest`, `TransactionBeginTest` | 43 passed |
| Last, on the final build: `LiveDeviceTest` without the corpus case, `MSSQLDiscardedTransactionTest` | 26 passed |

The four wide sets took 2 to 5 minutes each, running at the same time. The product code did not change after them.

The corpus fails 63 of 962 checks on SQL Server and 64 of 936 on PostgreSQL, the same counts as before. The 63 are the IDs the fixture's comments list. The 64 were compared by count only, because the earlier log was truncated.

The documentation checks pass: `check_notes.py`, `check_size.py`, `check_links.py` with `--index-coverage`, `check_quotes.py` and `check_paths.py`. `check_d4.py` was not run, as no D4 example changed.

## Known gaps

- **Not run:** ODBC and OLE DB connections, a custom device, other server versions, Release. An ODBC connection to SQL Server does not override `IsTransactionDiscarded`, so whether it has the same defect is unknown.
- **No test of its own:** the refusal after a loss at a server link and for a catalog change; 106213 through `SQLExecute` and `SQLQuery`, which the migration note says is new; a missing `@retval` while reading.
- **One case remains, by design.** With implicit transactions off, a program can leave its transaction open, lose it in an `Execute` and end without an error. The client's next statement then runs with no transaction. The engine cannot tell this from a program that ended its transaction on purpose. There is a `NOTE:` at `_callLossCause`.
- **Reading on from a cursor that was already open** is refused only when the cursor next needs a connection, as with 106213.
- **Cosmetic, from reading the code:** a deferred column read refused inside `SQLDeviceSession.Open` may carry 114112 twice in its chain of messages.
- `CheckNotHalfCommitted` was public. It was new in 4.0 and no document told an extension to call it, so the rename has no migration note.

## Review findings

The sections above are the implement stage's account. Where this one differs, this one is right.

**Read:** the whole diff of `ticket(implement): bug-work-after-a-lost-transaction-is-stored-on-its-own`, and around it the begin, commit, rollback and end-of-call code of `ServerProcess`, the deferred handlers, `DeviceSession`, `SQLDeviceSession` with its connection pools, both cursor classes, `SQLQuery`, `SQLExecute`, deferred column reads, and the connection and command classes.

### Fixed in this pass

- **A browse cursor that lost its own connection still cost the program its transaction.** The implement stage left browse cursors out of the second question in `FetchNext` only. The first question there, and the one asked when a cursor is opened, still took the browse connection's loss for the session's. So a dropped connection or a deadlock on a browse cursor rolled back the program's work, and since this change also refused what it did next. Both sites now go through `SQLDeviceCursor.CostsTheSessionItsTransaction`, and `FetchNext` asks once, after the cursor is released. The new case `LivePGSQLDeviceTest.ALostBrowseConnectionDoesNotCostTheProgramItsTransaction` ends the browse connection at the server while it is being read. It fails with 114112 when the browse exception is taken out, and passes with it. It covers the fetch; the open has no case of its own.
- **Documentation.** `nested-transactions.md` said that a transaction is no longer lost once PostgreSQL has gone back to a savepoint. That holds for the connection, but the engine keeps a loss it has been told of, so the sentence now says so. The migration note mentions the browse cursor, and `AGENTS.md` has the new case and counts (34 cases in `LivePGSQLDeviceTest`).

### Checked, and nothing to change

- **When the refusal ends.** `_callLossCause` is cleared at the end of the outermost call on every path, a client's commit included. A rollback is exempt through `InRollback`, also for the catalog's undo.
- **Browse connections are not reused after a loss.** `ReleaseConnection` disposes them even when their commit fails, so the new refusal in `SQLCommand` cannot meet a stale one.
- **Callers that open a statement outside the device's error handling** (reconciliation, and `SQLQuery` finding out its columns). They do not report a loss themselves, but the next statement or the commit does, through the connection's own check.
- **The bounded rollback loop, resource clean-up in `SQLQuery`, and type safety of the missing `@retval`:** read, no finding.
- **The implement stage's tests:** each covers a different path, and none was cut.

### Major findings, tickets and tripwires

None filed and no new tripwire. The one defect found had a local fix. The one case that remains by design already has its `NOTE:` at `_callLossCause`, and I agree with it: the engine cannot tell it from a program that ended its transaction on purpose.

### Still not covered

The implement stage's list under *Known gaps* stands: ODBC and OLE DB connections, custom devices, other server versions, and no test of its own for the refusal at a server link, for a catalog change, or of 106213 through `SQLExecute` and `SQLQuery`. The first two use the same check at a seam that `PartialCommitTest` covers for 106213. Release was not run here; CI runs it.

### What was run

Debug, after the fix, once, as four parts at the same time (7 m 17 s), against SQL Server 2016 LocalDB and PostgreSQL 16. The build has no errors.

| Part | Why | Result |
|---|---|---|
| Engine fixtures: the implement stage's set, plus column-change and library-drop rollback, server links, concurrency, session clean-up, cursors, error values and connection messages | what a refusal or a changed rollback would break | 247 passed |
| Coverage scripts matching `Transaction`, `Constraint`, `References`, `EventHandlers`, `Cursor`, and `Exceptions`, `ServerLink`, `SessionTables`, `SessionAndProcessScopedTables` (the name filter also takes in fixture cases with those words) | every engine area the diff touches | 224 passed, 7 skipped |
| `LiveDeviceTest`, the SQL Server store contract, parameter, spatial, discarded-transaction and version fixtures | the SQL Server device and connection | 69 passed, 1 skipped (the corpus roll-up, a warning) |
| `LivePGSQLDeviceTest`, `PGSQLStatementSavepointTest`, the PostgreSQL store fixtures | the shared SQL device code | 66 passed, 1 skipped (the corpus roll-up, a warning) |

The documentation checks pass: `check_notes.py`, `check_size.py`, `check_links.py` with `--index-coverage`, `check_quotes.py` and `check_paths.py`.
