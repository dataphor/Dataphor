# Transactions inside transactions on a SQL device

How a D4 transaction inside another one reaches the database, and what a statement the database refuses costs. Part of the [Dataphor architecture](../../architecture.md); what every device does with the plan nodes it claims is on the [devices](../devices.md) page, and what a transaction level is on [sessions, processes and plans](../sessions-processes-plans.md).

A process can have several transaction levels open, one inside another. A database connection has one transaction. `SQLDeviceSession` begins, commits and rolls back that one transaction for the outermost level, and uses savepoints for the rest. A savepoint is a named point inside a transaction that the database can go back to, undoing the work since. There are two kinds here, and neither can do the other's job.

## A savepoint for each inner level

Every connection that supports savepoints gets one for each level inside the outermost. `RequestConnection` sets it when a statement first needs the connection at that level, so a level that never touches the device costs nothing. Committing the level releases the savepoint; rolling the level back goes back to it. A connection takes part only if its `SavepointCount` says it was used at that level.

An inner rollback that fails is raised. At the outermost level a failure is ignored, because the connection is given up and the database discards the work with it; inside, the outer levels would go on over work that was not undone.

An inner commit or rollback may find a cursor still reading on the connection. The cursor can belong to an outer level, so the connection is taken back from it and the cursor kept, as when any other statement needs the connection.

**Whether there are savepoints is the connection class's to say**, through `SQLConnection.SupportsSavepoints`, which is false unless a class overrides it. `DotNetConnection` passes on the driver's own answer, which is false for ODBC. `MSSQLConnection` answers for itself, because `SqlTransaction` has savepoints but does not say so through `DbTransaction`. Without savepoints a session does what every session did before: `DeviceSession` logs the inverse of each row it inserts, updates or deletes at an inner level and runs those on rollback. That undoes neither SQL sent through `SQLExecute` nor the rows of a dropped table. The log is not kept where savepoints do the work, and both choices are one question, `DeviceSession.SupportsNestedTransactions`.

## A savepoint for each statement, on PostgreSQL

PostgreSQL makes the whole transaction unusable when any statement in it fails. A level savepoint does not help a program that handles the error inside the level and goes on to commit it: going back to the start of the level would lose the level's earlier work. So `PostgreSQLConnection` also sets a savepoint, `DAEStatement`, before each statement in a transaction. SQL Server undoes a refused statement by itself and needs none.

- **It is text in front of the statement**, so it costs no trip to the server of its own. The exception is a command that is only described and not executed, whose text the server does not run either; there it is a command of its own.
- **The next statement goes back to it, not the failed one.** A fetch can fail while its reader is open, and nothing can be sent until that is closed. The connection records the failure, and the next statement, savepoint or commit begins with `rollback to savepoint`.
- **It counts as set only once the server has answered.** The driver can fail before it sends anything, on a parameter value it cannot convert for instance, and then the savepoint was never set.
- **A deadlock or a serialization failure (SQLSTATE class 40) still costs the transaction.** The server is asking for the whole of it to be run again, and going on from a savepoint would meet the same conflict.

`SQLDeviceSession.CreateConnection` turns this on, through `SQLConnection.UseStatementSavepoints`. The PostgreSQL catalog store uses the same connection class and leaves it off.

## When the transaction is lost anyway

SQL Server discards a transaction outright on some errors and refuses to go back to a savepoint in it. A connection that knows its transaction is gone (`TransactionFailure`) refuses to commit it, set a savepoint in it or release one, with error 127125, rather than ask the database: PostgreSQL answers the commit of an aborted transaction by rolling back without an error. The device reports such a failure as 114112 and the engine rolls back every level.

Going back to a savepoint is tried even then, because PostgreSQL gives an aborted transaction back usable. If it succeeds, the connection can be used again, but a loss the device has already reported to the engine still stands.

**Work after the loss is refused.** SQL Server runs a statement sent after it has discarded the transaction outside any transaction, and keeps what it did. So once a device has reported a loss, `ServerProcess.CheckTransactionAcceptsWork` refuses all device work, reads included, with the failure that lost the transaction, until one of these:

- the program or the client has rolled back the outermost level itself;
- a program that began the lost transaction itself, with implicit transactions off, begins another;
- the outermost call has ended, so the next statement starts afresh.

A rollback is never refused. Nor is beginning a transaction, but a level begun after the loss of one the call did not begin accepts no work, and is rolled back when the call ends. A cursor that is already open is refused only when it next needs a connection.

`DeviceSession` asks before each of its four work methods. `SQLDeviceSession.RequestConnection` asks too, because SQL sent through `SQLExecute` or `SQLQuery` and deferred column reads come straight to it. The same check refuses work on a level whose commit failed part-way, with error 106213.

**SQL Server's client can be late to say that the transaction is gone.** When the error arrives while a reader is being read, the client marks the transaction only as that reader is closed. So `SQLDeviceCursor` and `SQLQuery` ask after they have released the cursor. A browse cursor is left out: it reads on a connection of its own, so what it loses is not the program's transaction.

`SQLConnection.IsTransactionDiscarded` is what they ask. It is false unless a connection class overrides it, and `MSSQLConnection` does. `SQLCommand` also asks it before each statement and refuses with 127125, for a loss nobody has noticed. That is the only guard the SQL Server catalog store has, since no device session stands above its connection. PostgreSQL needs none of this: it refuses what follows in an aborted transaction by itself.

A connection can also be found closed, by an inner rollback for instance, while outer levels are still open. `RequestConnection` replaces a closed connection only when no transaction was on it. With one on it the statement fails with 114112, because on a new connection the outer levels would commit without the work the lost one held.

## What the catalog must not undo twice

A rolled-back `create table` or `drop table` has two parts: the table in the database and its definition in the catalog. The catalog device session undoes the definition, after the other devices have rolled back, by running the opposite statement, which the device is then sent too. Where the database has already undone the level, that statement is wrong: a table the savepoint has just given back would be created a second time, or dropped with its rows. So `SQLDeviceSession` ignores a definition change during a rollback if the database undid the level.

The session records that when it rolls a level back, and clears it when it commits one. The second half matters where a commit fails part-way, after this session has committed and before another participant has. The database can no longer undo the level, so there the opposite statement has to run.

## The catalog store does it differently

`SQLStore` keeps a log of inverse statements for inner levels and does not use savepoints, although all three of its databases have them. That is a choice. The log holds plain writes made on the store's own connection, it is the same code on every store, and the server's own catalog depends on it.

## Where this is tested

`PGSQLStatementSavepointTest` covers the statement savepoint through the connection class alone, and `MSSQLDiscardedTransactionTest` the refusal of a statement after SQL Server has discarded the transaction. `LivePGSQLDeviceTest` and `LiveDeviceTest` cover both kinds of savepoint through D4 against real servers, sharing the cases in `NestedDeviceLevelCases`, and `LiveDeviceTest` the work refused after a loss. All four need a database server; the root `AGENTS.md` says how to name one. `LostTransactionTest` needs none: it covers what the engine does about a loss, on an in-memory device that reports one.
