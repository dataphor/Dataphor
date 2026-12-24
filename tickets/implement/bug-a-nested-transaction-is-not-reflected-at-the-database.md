description: A transaction inside another transaction does not exist at the database, so rolling back the inner one can leave its work in place or destroy the outer one, and on PostgreSQL one failed statement costs everything. Use database savepoints so that rolling back an inner transaction, or handling a failed statement, does what D4 says it does.
prereq: bug-a-lost-transaction-is-reported-as-no-transaction
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Connection/SQLConnection.cs, src/engine/Server/Connection/DotNetConnection.cs, src/engine/Server/Connection/DotNetCommand.cs, src/engine/Server/Connection/MSSQLConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, libraries/SQLDevice/Source/SQLDevice.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Store/SQLStore.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections/when-a-device-statement-fails.md, docs/users-guide/dataphor-service.md, AGENTS.md
difficulty: hard
repro: verified
----
Gardener, 2026-12-24: required for the 4.0 release cut is that an error handled inside `try ... commit;` on a PostgreSQL device is not replaced by *No transaction in progress*; do the savepoint design if it stays contained. It does: the prototype touched seven source files, and no D4 semantics, operator signature or error code changed.

## What is wrong today

`SQLDeviceSession` starts, commits and rolls back a database transaction only for the outermost D4 level. Measured on 2026-12-24 on PostgreSQL 16.2 and SQL Server LocalDB, each case on a fresh instance and database:

| Case | PostgreSQL before | SQL Server before | Both with the prototype |
|---|---|---|---|
| Error handled inside `try ... commit;` | *No transaction in progress* | works | works |
| Outer writes 1, inner writes a second row and fails, inner rolled back, outer committed | everything lost, error 25P02 | row 1 kept | row 1 kept |
| Inner level runs `SQLDevice.SQLExecute` insert, inner rolled back | not measured (the probe named the wrong table) | **the insert stays** | SQL Server: undone |
| One statement inserts 1, handles a failed `Execute`, inserts 2 | **reports success and stores only row 2** | both rows | both rows |
| Inner level drops and re-creates a table, inner rolled back | **table is empty** | **table is empty** | original rows back |

## Why two kinds of savepoint are needed

A savepoint per D4 level is not enough. In the required case nobody rolls the inner level back: the error is handled *inside* it and the program goes on to commit. PostgreSQL has by then aborted the transaction, and going back to the start of the level would lose the level's earlier work. So:

- **Level savepoints, every connection that supports them.** One per D4 level below the outermost: set when a statement first needs the connection at that level, released on commit, rolled back to on rollback. Setting them late means a level that never touches the device costs nothing.
- **A statement savepoint, PostgreSQL only.** One before each statement in a transaction, so that a refused statement undoes itself and leaves the transaction usable. That is what SQL Server does by itself, and what PostgreSQL's ODBC and JDBC drivers offer as an option.

## The design, as prototyped

**`SQLConnection`** gains `SupportsSavepoints` (false by default, so a connection class that has none says so), `SavepointCount`, and set, release and rollback-to operations that name the savepoints themselves. `BeginTransaction` resets the count. A successful rollback to a savepoint clears `TransactionFailure`; a failed one sets it.

**`DotNetConnection`** implements them over `System.Data.Common.DbTransaction` (`Save`, `Release`, `Rollback(name)`), asking the transaction's own `SupportsSavepoints`. `SqlTransaction` does not implement that generic form (its assembly has no `SupportsSavepoints` member), so **`MSSQLConnection`** overrides: `SqlTransaction.Save(name)`, `Rollback(name)`, nothing for release, and `TransactionDoomed` (127125) when asked to roll back a doomed transaction to a savepoint. ODBC and OLE DB are expected to answer false and keep today's behaviour; that was not run.

**`SQLDeviceSession`**: at the end of `RequestConnection`, for the execute pool, set savepoints until `SavepointCount` is `Transactions.Count - 1`. An inner commit or rollback acts only on a connection whose `SavepointCount` equals `Transactions.Count - 1`. It first takes the connection back from an open cursor *without* disposing the cursor, because the cursor may belong to an outer level. A failed inner rollback must be raised, not swallowed as the outermost one is.

**`DeviceSession`** keeps a log of inverse row operations for nested levels and replays it on rollback. It must stop where the database does the work, and that depends on the connection, not the device, so add a virtual `SupportsNestedTransactions` to the session (default: the device's) and have the three logging conditions ask it.

**The catalog's compensating DDL must be skipped for a level the database has undone.** After the devices roll back, the catalog device session undoes its own log by sending the device `drop table` for a create and `create table` for a drop. With savepoints that is wrong work on a table already restored: on SQL Server the redundant `create table` failed, the error was only logged, and the *outer* level's row was silently lost. In `SQLDeviceSession.InternalExecute`, return early for a `DDLNode` when the process is rolling back, `Device.UseTransactions` is on, and either no level is left on the session or the connection supports savepoints. `MemoryDeviceSession.InProcessRollback` is the predicate; move it up to `DeviceSession`, still protected, since `Frontend` and `SimpleDevice` use it.

**`PostgreSQLConnection`**, statement savepoint:

- Off by default, switched on by `SQLDeviceSession.CreateConnection`, so the catalog store's connections are unaffected.
- Prefix the statement text: `savepoint s;` for the first in a transaction, `release savepoint s;savepoint s;` after that. The driver sends it in one round trip. Measured on loopback, best of 3 × 1,500 statements: insert 0.106 → 0.176 ms, single-row read 0.163 → 0.229 ms. `NpgsqlTransaction.Release` as its own call was slower (0.215 and 0.268). Three alternated runs of a 3,000-insert, 3,000-read D4 loop showed no large difference, on a clock that reads whole seconds.
- After a failure, do not roll back at once: a failed fetch still has its reader open. Record it, and roll back to `s` before the next statement, savepoint or commit. A rollback of the level or the transaction makes that unnecessary.
- `IsTransactionFailure` answers false for a recoverable failure. It stays true when there is no savepoint and for SQLSTATE class 40 (serialization failure, deadlock), where the remedy is to retry the whole transaction.
- `InternalCommitTransaction` raises `TransactionDoomed` when `TransactionFailure` is set. PostgreSQL answers a commit of an aborted transaction by rolling back without an error.
- **Trap the prototype did not handle:** record `s` as set only when the statement succeeded or the *server* refused it. If the driver fails before sending (a value it cannot convert), `s` was never set and the next `release savepoint s` fails.

## The catalog store stays separate

`SQLStore` logs and replays nested levels itself. Keep that. Its log holds plain writes on its own connection, it works on all three back ends, and changing it would put the catalog's persistence at risk for no behaviour anybody has reported. Its header blames "the lack of savepoint support in the target DBMS"; reword that to say it is a choice, and why.

## What an application will notice

- PostgreSQL: a refused statement no longer raises 114112 or ends the transaction. The application sees the connection's *Exceptions occurred while executing SQL command.* with the server's error under it, and decides itself whether to roll back.
- Both: rolling back an inner transaction undoes everything done in it on the device, including SQL sent through `SQLExecute`.
- PostgreSQL: each statement that writes uses a subtransaction. PostgreSQL's documentation describes extra cost once one transaction has more than 64; that was not measured. Put it in a `NOTE:` at the prefix.

## Corpus, measured with the prototype (without the prerequisite)

- PostgreSQL: 936 cases, **64 fail, down from 167**; the *No transaction in progress* family is empty. The other 22 cases of `LivePGSQLDeviceTest` pass. `ADeviceErrorInsideATransactionRollsItBack` fails because it asserts the loss this ticket removes.
- SQL Server: 962 cases, **63 fail, the recorded figure**. Its 12-case family *Cannot drop the table '...TestTable'* now reads *No transaction in progress*, because the doomed transaction is noticed earlier. With the prerequisite in place those twelve should name the transaction failure; measure it before writing the pattern. `LiveDeviceTest` was not run to its end: nine other cases passed before a timeout, and the rest are unmeasured.

## TODO

- Implement the above. Keep each file's line endings, tabs and byte-order mark (`MSSQLConnection.cs` has one; `SQLConnection.cs`, `DotNetConnection.cs`, `PostgreSQLConnection.cs`, `SQLDevice.cs` and `Device.cs` do not).
- Rewrite the `IsTransactionFailure` remarks in `PostgreSQLConnection.cs`: they say no savepoint is ever in play. Its accepted-tradeoff `NOTE:` about user severity for constraint violations rests on nobody being able to see the difference, and now they can; point it at `feat-pgsql-constraint-violations-are-user-errors`.
- Rewrite `ADeviceErrorInsideATransactionRollsItBack` to assert the new behaviour: 42883 is reported, the process is still in its transaction, and the earlier row is there after the commit.
- Add live cases to both fixtures: an inner rollback undoes a `SQLExecute` write and keeps the outer row; an inner drop and re-create is given back with its rows *and* the outer level's row survives. On PostgreSQL also: the `try ... commit;` reproduction, the insert/handled failure/insert case, and a driver-side failure followed by another statement.
- Update the failure families and counts in both fixtures, `AGENTS.md` and `docs/users-guide/dataphor-service.md` (the 104-of-167 paragraphs, the twelve-of-63 one, and the paragraph saying a PostgreSQL transaction is unusable after any failed statement). Re-measure rather than copying the figures above.
- Migration note in `when-a-device-statement-fails.md` (1,254 words before the prerequisite). Architecture text in a new page under `docs/architecture/devices/`, linked from `docs/README.md`: `devices.md` measured 1,499 words of 1,500, so make room for its link. Run the documentation checks.
- Live servers: `initdb` a trust-authentication PostgreSQL cluster on a spare port, and `sqllocaldb start MSSQLLocalDB`. The two live fixtures use different servers, so run them at the same time. Alone, the SQL Server corpus case took 2 m 14 s. Also run `TransactionBeginTest`, `PartialCommitTest`, `ConnectionTransactionLevelTest`, the `Transaction.Atomicity` scripts and both `*DeviceTranslationGoldenTests`.
