description: A program that turns off Dataphor's automatic transactions and then stores a row in a table held in an external database is told the row was stored, and can read it back for the rest of its session, but the database never receives it and the row is gone the moment the program disconnects.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Connection/SQLConnection.cs
severity: corruption
likelihood: unusual
repro: verified
tradeoffs: It only happens when a program has deliberately switched the automatic per-statement transaction off and then writes without opening a transaction of its own, which the documentation arguably already tells it not to do - so a maintainer may fairly say the right answer is a sentence in the documentation rather than a change in shared device code that every SQL device and every SQL-backed catalog store goes through.
----
## What happens

By default the engine wraps every statement that crosses its interface in a transaction and commits it when the statement succeeds - the Transactional Call Protocol, described in `docs/developers-guide/modeling-process-logic.md`. A session can switch that off with `SetUseImplicitTransactions(false)` (or for new processes with `SetDefaultUseImplicitTransactions(false)`, or by updating `System.Processes`), which is how a program takes transaction management into its own hands; a library upgrade script runs this way, and so does the command-line prompt's transaction case.

With it off, and with no transaction of the session's own open, a write to a table held on a SQL device reports success and is lost. The session can read the row back - so nothing looks wrong from inside - and the database never receives it.

**Measured 2026-12-10 against PostgreSQL 16.2**, on a device created as `class "PostgreSQLDevice.PostgreSQLDevice"`, with the built command-line runner (`dataphor d4 run --in-process`), three statements:

```
SetLibrary('<a library whose default device is the SQL device>');
SetUseImplicitTransactions(false);
insert table { row { 9997 ID, ... } } into <a table on that device>;
```

A fourth statement in the same run then counts the table from D4 and gets 2 (the row that was already committed, plus this one). `psql` against the same database at the same moment holds 1. Running the identical insert without the second statement - that is, with implicit transactions at their default - leaves the row in the database. The same three statements with `PrepareApplicableDeviceCases` from the device-coverage corpus in place of the insert wrote none of its 936 rows and reported success.

So the write goes out on a connection that is inside a transaction nobody commits, and that connection is later thrown away.

## Why it matters

The write is reported as having succeeded and is visible to the session that made it, so there is no signal of any kind - not an error, not a warning, not a differing row count. Any later read in the same session agrees with the writer. Only another connection, or the same program after reconnecting, sees that the data is not there.

It is also the reason an obvious-looking repair for the device-coverage corpus does not work: `debt-the-device-corpus-loses-the-results-before-its-first-failure` records switching implicit transactions off as a lead and this is why that lead was rejected.

## What should happen instead

Two defensible answers, and the choice is part of the work:

- **Commit it.** With no transaction open there is nothing for a rollback to retreat to, so the honest reading of "no transaction" is one statement, one commit - which is what the connection would do in autocommit. This is the behaviour a program would expect from the equivalent SQL.
- **Refuse it.** Say plainly that a write to a device needs a transaction when implicit transactions are off, with an error naming the device, and document it in `docs/migration-notes/d4-transactions.md`. Noisy, but it cannot lose data, and it is a small change.

What is not defensible is the current behaviour, which reports a success that did not happen.

## Where to look

Not yet confirmed, and the reason this is filed `static` on the site while the behaviour itself is verified. `SQLDeviceSession` in `libraries/SQLDevice/Source/SQLDevice.cs` begins a transaction on a connection only when the device session has a transaction (`AddConnection` and `RequestConnection` both test `Transactions.Count > 0`), and `ReleaseConnection` disposes an execute-pool connection without committing when `Device.UseTransactions` is false or `Transactions.Count == 0`; `Dispose` commits open transactions on the *browse* pool's connections and not on the execute pool's. So either a connection is in a transaction at a point where that code believes it cannot be, or the write is reaching the server through a path that does begin one. What would confirm it: read `pg_stat_activity` while such a session is still alive and see whether its backend is `idle in transaction`, or trace what `SQLConnection.BeginTransaction` is called with on that connection.

A neighbouring finding in the same file is `bug-a-nested-transaction-is-not-reflected-at-the-database`, which is about a *nested* transaction having no existence at the database. This is a different site and a different defect - no transaction at all rather than an inner one - but a savepoint rework of that code would pass through here, so whoever takes either should read both.

## The reproduction this owes

A case in `tests/DAE.Server.Tests`, gated on `DATAPHOR_TEST_PGSQL` and so sitting with the other live PostgreSQL device cases: switch implicit transactions off on the process, write a row to a table on the device, and assert through a connection of the fixture's own (`TestEnvironment.ExecuteOnPGSQL`, which the database housekeeping already uses) that the row is there. The existing `Transaction.*` coverage scripts cannot host it: they are the engine's transaction coverage and run with no database server.
