description: A transaction inside another transaction did not exist at the database, so rolling back the inner one could leave its work in place or destroy the outer one, and on PostgreSQL one failed statement cost everything. Database savepoints now make an inner rollback undo exactly the inner work, and make a refused statement undo only itself.
prereq: bug-a-lost-transaction-is-reported-as-no-transaction
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Connection/SQLConnection.cs, src/engine/DAE/Connection/ConnectionException.cs, src/engine/DAE/Connection/ConnectionException.resx, src/engine/Server/Connection/DotNetConnection.cs, src/engine/Server/Connection/DotNetCommand.cs, src/engine/Server/Connection/DotNetCursor.cs, src/engine/Server/Connection/MSSQLConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, libraries/SQLDevice/Source/SQLDevice.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Store/SQLStore.cs, tests/DAE.Server.Tests/NestedDeviceLevelCases.cs, tests/DAE.Server.Tests/PGSQLStatementSavepointTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/architecture/devices/nested-transactions.md, docs/migration-notes/devices-and-connections/when-a-device-statement-fails.md, docs/migration-notes/devices-and-connections/the-postgresql-device.md, docs/users-guide/dataphor-service.md, AGENTS.md
difficulty: hard
repro: verified
----
The 4.0 requirement is met: an error handled inside `try ... commit;` on a PostgreSQL device no longer turns into a lost transaction, and the work done before the error is stored. No D4 semantics, operator signature or error code changed. The text of 127125, new in 4.0, did.

## What was built

[docs/architecture/devices/nested-transactions.md](../../docs/architecture/devices/nested-transactions.md) describes the design. In short:

- **A savepoint for each inner D4 level**, on every connection that supports them (SQL Server, PostgreSQL). `SQLDeviceSession` sets it when a statement first needs the connection at that level, releases it on commit and goes back to it on rollback.
- **A savepoint before each statement, PostgreSQL only**, as text in front of the statement. `SQLDeviceSession.CreateConnection` switches it on, so the catalog store's connections are unaffected.
- **The row-operation log stands down** where savepoints do the work (`DeviceSession.SupportsNestedTransactions`, `LogsRowOperations`).
- **The catalog's compensating create or drop is skipped** during a rollback the database has already done.
- **`SQLStore` keeps its own log**; its header now says that is a choice.

## Where it differs from the ticket

- **When the compensating statement is skipped.** The ticket gave a condition on the current state. The code uses a flag instead (`_databaseUndidLastLevel`), set by a rollback and cleared by a commit. The difference is a commit that fails part-way: this device has committed the level and another participant then fails, so the database can no longer undo it and the compensating statement has to run.
- **Failures the ticket did not list**, all handled in `PostgreSQLConnection` or `DotNetCursor`:
  - A command opened only for its schema does not run its text, so the savepoint is sent as a command of its own.
  - An error can arrive when a reader is closed. `DotNetCursor.Dispose` used to let it past the connection, which now hears of it.
  - A timeout reaches us as the driver's exception and not the server's, but the server has cancelled the statement.
- **Two teardown fixes met along the way.** `DeviceSession.EnsureTransactionsRolledback` and `ServerProcess.InternalDispose` stopped at the first inner rollback that threw. An inner rollback can throw now, so both go on through every level and report the first error.
- **ODBC was run**: ODBC Driver 17 answers `SupportsSavepoints` false, so such a device keeps the old behaviour. OLE DB was not run.

## Tests added

| Test | What it verifies |
|---|---|
| `LivePGSQLDeviceTest.ADeviceErrorInsideATransactionLeavesItUsable` (replaces `...RollsItBack`) | 42883 is reported, the process is still in its transaction, and the earlier row is there after the commit |
| `LivePGSQLDeviceTest.AProgramThatHandlesADeviceErrorKeepsItsWork` (3 cases) | the `try ... commit;` reproduction; insert, handled failure, insert in one statement; inner rollback after an error with the outer row kept |
| `AnInnerRollbackUndoesADirectWriteAndKeepsTheOuterRow`, in both live fixtures | a `SQLExecute` write goes with the inner level, and the outer row stays |
| `ARolledBackDropIsGivenBackWithItsRows` (2 cases), in both live fixtures | drop and re-create, rolled back at the outermost level and inside another; the rows come back and the outer row survives |
| `AnOuterCursorReadsOnAfterAnInnerTransactionEnds`, in both live fixtures | a cursor opened in the outer transaction reads all forty of its rows although it holds the connection when inner transactions are committed and rolled back |
| `LivePGSQLDeviceTest.ACreateTheDatabaseCommittedIsUndoneWhenTheRestOfTheCommitFails` | the part-way commit above |
| `PGSQLStatementSavepointTest` (new, 17 cases) | through the connection class alone: refused, never sent, timed out, schema only and refused after the last row, each first in its transaction and after another statement; a caller's savepoint survives a refusal; a commit after one keeps the rest; without the savepoint the commit is refused; a deadlock still costs the transaction |

`LivePGSQLDeviceTest.ARefusedQueryLeavesTheSessionUsable` now runs its read and drop in the transaction the query was refused in, as its SQL Server sibling does.

Before the fix the new D4-level cases failed on both servers as the ticket describes, with three exceptions. The part-way commit case passes on the old code and is a guard. The one-statement case failed at that point on a syntax error of my own, since fixed. The outer cursor case was written last and not run on the old code. Nine deliberate faults in the finished code were each caught by a case, except one: leaving the statement savepoint unreleased before a level savepoint changes no result and only nests the server's savepoints deeper.

## What was run

Everything through `--filter`, on PostgreSQL 16.2 and SQL Server 2016 LocalDB. All pass.

- `LivePGSQLDeviceTest` and `LiveDeviceTest`, every case (32 and 18), though not in one run: the corpus and refused-query cases were run again after the recorded families were updated, and the outer cursor case was added after that. No product code changed in between.
- `PGSQLStatementSavepointTest`, `PGSQLStoreContractTests`, `PGSQLStoreEnsureDatabaseTest`, `MSSQLStoreContractTests`, `SQLiteStoreContractTests`, `MSSQLTextParameterTest`, `MSSQLBinaryParameterTest`, `MSSQLSpatialColumnReadTest`, `MSSQLVersionMatrixTest`, `ODBCParameterTest`.
- `TransactionBeginTest`, `PartialCommitTest`, `ConnectionTransactionLevelTest`, `LostTransactionTest`, `RolledBackDropTest`, `ColumnChangeRollbackTest`, `CatalogRollbackSnapshotTest`, `DeviceClassAttributeRollbackTest`, `FailedRegistrationCleanupTest`, `AbandonedSessionCleanupTest`, `DeferredDeviceStopTest`, `DeviceShutdownTest`, `ApplicationTransactionTest`, `NativeSessionCleanupTest`, `ServerLinkConnectionTest`, `ServerLinkUserRollbackTest`, `Name~Transaction.Atomicity`, and both `*DeviceTranslationGoldenTests`.
- The documentation checks: links, page sizes, migration notes, path hygiene, D4 examples, quoted blocks.

**Corpus.** PostgreSQL: 936 cases apply and 64 fail, down from 167. Of the 104 that recorded a lost transaction, 103 pass; the last, 893, drops its own table twice, and is added to `device-corpus-expectations-the-engine-contradicts`. No case newly fails. SQL Server: 962 apply and 63 fail, the same cases as before. The twelve doomed-transaction ones now say *The server has discarded this transaction*, and the pattern follows.

**Cost.** Measured through the connection class on loopback, best of 4 rounds of 1,500: an insert went from 0.106 to 0.200 ms, a single-row read from 0.134 to 0.188 ms.

## Known gaps, and where to look hardest

- **A custom SQL device whose database commits definition changes by itself.** The compensating statement is skipped at the outermost level whatever the connection class. SQL Server and PostgreSQL both roll definitions back, so it is right for them; a device over a database that does not would lose that compensation.
- **More than 64 writing statements in one PostgreSQL transaction.** PostgreSQL documents extra cost beyond that. Not measured; there is a `NOTE:` on `RunStatement`.
- **Raw SQL through `SQLExecute` on PostgreSQL.** A `savepoint` set in one call is gone by the next, and the server refuses `set transaction isolation level` after a savepoint. Both are in the migration note. The second was confirmed with `psql`; neither has a test.
- **PostgreSQL 13, 14 and 18, and SQL Server 2019 and 2022, were not run.**

## Documents changed

A new architecture page and its links, two migration notes and corrections to two others, the user's guide, the Developer's Guide sentence on nested transactions, and `AGENTS.md` (counts and corpus figures). Two planning tickets were updated: `device-corpus-expectations-the-engine-contradicts` (check 893 and the changed message) and `refused-alteration-keeps-the-new-definition` (its option B rested on this defect).
