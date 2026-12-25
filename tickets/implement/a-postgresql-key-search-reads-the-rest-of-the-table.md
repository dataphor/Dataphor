description: Looking up one row of a large PostgreSQL table by its key makes the database send every row that sorts after it, so joining Dataphor's own data to such a table can take minutes where SQL Server takes seconds.
architecture: docs/architecture/devices/postgresql-device.md
files: libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, libraries/SQLDevice/Source/SQLDeviceCursor.cs, src/engine/Server/Connection/DotNetCursor.cs, src/engine/Server/Connection/DotNetCommand.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, tests/DAE.Server.Tests/PGSQLStatementSavepointTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/postgresql-device.md, docs/migration-notes/devices-and-connections/the-postgresql-device.md, AGENTS.md
repro: verified
difficulty: medium
----
# Read a PostgreSQL query through a server-side cursor, in batches that grow

To find a row by key, or to show the first page of a browse, the engine asks the device for the rows at or after a key, in key order, reads a few and closes the cursor. The PostgreSQL connection class runs that as a plain statement. The driver (Npgsql) has no way to ask for part of a result, so the server sends the whole remainder of the table and closing the reader waits for it. SQL Server does not have the problem because `MSSQLCommand` opens the statement with `sp_cursoropen`.

## Design

Inside a transaction, `PostgreSQLCommand` declares a cursor and fetches from it:

```
<prefix>declare DAECursor no scroll cursor for <statement>;fetch forward 20 from DAECursor
```

That is one trip to the server. When a batch has been read to its end and was full, the next is `fetch forward <n> from DAECursor`, with `n` double the last, up to 10,000. A batch that comes back short is the end of the result. Closing early discards at most the rest of one batch, which is never more than 20 rows beyond the number already read, so the cost follows the rows used.

**When.** All of: `CursorLocation` is `SQLCursorLocation.Server`, the connection is `InTransaction`, `CommandBehavior` is `Default`, `CommandType` is `Statement`. Otherwise `base.InternalOpen`, as today. `Automatic` keeps today's behaviour, unlike `MSSQLCommand`, which takes any text beginning with `select`: `SQLQuery` passes an application's own text, and `declare` refuses `select ... into` or several statements.

**Who asks.** `SQLDeviceCursor.AcquireConnection` sets `_command.CursorLocation = SQLCursorLocation.Server` beside `LockType`; its statement is always a single select. For SQL Server that is what `Automatic` already chose, and the other connection classes do not read the property. `CatalogDeviceTable` already asks for `Server`, in a transaction and on a connection of its own, always over `select * from DAE...`, so catalog queries over the PostgreSQL store change too. Scalar and single-row results, deferred column reads and `SQLQuery` do not ask, and stay plain.

**Closing.** The cursor is not closed when the reader is, because that would add a trip to every small query. The connection remembers that it is open, and the close goes in front of the next statement, in the text `RunStatement` already prefixes: `close DAECursor;` first, then the savepoint text. One name is enough: a connection has one active cursor at a time (`SQLConnection.SetActiveCursor` refuses a second), and nothing else runs on it while one is being read.

The rules for that flag, which sit beside `_statementSavepointState`:

- Set when the open succeeds. An open the server refused has left no cursor once the statement savepoint is rolled back to.
- In the `Aborted` state the prefix is `rollback to savepoint` alone. The cursor was declared after that savepoint, so the rollback destroys it, and a `close` would fail.
- Cleared like the savepoint state: only once the server has answered, because text in front of a statement the driver never sent has not run.
- `RunStatement` returns early today when `UseStatementSavepoints` is off. The close is still needed then, without savepoint text (the catalog store's connections).
- `EndStatementSavepoint` closes the cursor before it releases, so none outlives a caller's `SetSavepoint`. Commit and both rollbacks only clear the flag, because the server drops the cursor itself. `InternalBeginTransaction` clears it.
- A later `fetch` does **not** go through `RunStatement`: moving the savepoint per batch would gain nothing. If it fails, `IsTransactionFailure` marks the state `Aborted` as for any statement, and the next one rolls back to the savepoint in front of the `declare`.

Use the same `_command` object for each `fetch`, with its parameters cleared, so the timeout and `DotNetCommand.Cancel` still apply.

## Why not the alternatives

- **A row limit on the exact-key search**: a browse uses the same request and goes on reading, so its first page would still cost the table.
- **A limit, then asking again from the last key**: a second statement at read committed sees a different snapshot, which changes the isolation.
- **Cancelling the statement on close**: it aborts the transaction and costs a second connection to the server.
- **A fixed batch of 20, as SQL Server has**: 1.1 s slower over 200,000 rows on loopback, and one trip per 20 rows on a network.

## Measured with a prototype

2026-12-25, PostgreSQL 16.2 on the same machine, Debug, one run each, a 200,000-row table keyed on text. D4 clock figures are whole seconds.

| | Plain | Cursor |
|---|---|---|
| Left join, 100 outer rows | 13 s | 1 s |
| Left join, 2,000 outer rows | not run | 1 s |
| Left join, 10,000 outer rows | stopped after 150 s (earlier ticket) | 5 s, 7.9 s whole process |
| Read all 200,000 rows, whole process | 2.9 and 3.2 s | 2.9 s doubling to 5,000; 3.1 s to 1,000; 4.2 s fixed at 20 |
| First 20 rows from the start, `psql` | 122 ms | under 1 ms |
| Grouped total over 3,000,000 rows, `psql` | 332 ms | 662 ms |

The cap of 10,000 was not itself measured.

With the prototype in, `PGSQLStatementSavepointTest` (17), the PostgreSQL store fixtures (16) and `LivePGSQLDeviceTest` passed, but for one case described below. The corpus case still matched its recorded failures.

Two facts confirmed in `psql`: a cursor goes on working after the savepoint it was declared under is released, and a change made after it was opened is not seen by it, as with a plain statement.

## Accepted tradeoff

PostgreSQL does not run a cursor's query in parallel, which is the last row of the table. Every table query the device sends has an `order by`, so the text does not say which will be read to the end. Grouped queries are not left out, because a search over one by its grouping column gains as much as any other. `Count(T)` and other single values stay plain and keep parallel plans. Record it as a `NOTE:` at the condition in `PostgreSQLCommand`, with the revisit condition: a deployment whose large grouped reports got slower.

PostgreSQL also plans a cursor for its first tenth (`cursor_tuple_fraction`), so it may prefer an index over a sort. The SQL Server device asks for the same with `option (fast 1)`.

## Edge cases & interactions

- Results of 0, 1, 19, 20, 21 and 60 rows, where a batch ends exactly at the end of the result: test.
- `Next` called again after the end returns false and sends nothing: same test.
- The server refuses a row in a later batch, with and without an earlier statement in the transaction: test, as a new `Mishap`.
- A failing row past what was read is never reached: test. This is the reproduction, and needs no timing.
- A cursor left part-read, then an insert, a refused statement, a schema-only open, and a caller's savepoint released or rolled back: test.
- A next statement the driver never sends leaves the cursor open and the flag set: test.
- A `drop table` straight after a part-read cursor over that table: the close goes first, or PostgreSQL refuses it as in use. By inspection of the prefix order.
- `UseStatementSavepoints` off: the next statement still closes the cursor: test.
- No transaction (`UseTransactions` false, or implicit transactions off): plain statement, by inspection.
- A cursor switch (`SQLDeviceSession.TakeTheConnectionBackFrom`) and reading on afterwards: existing `LivePGSQLDeviceTest` cases.
- Process abort while a batch is read: `SQLDeviceCursor.FetchNext` checks per row, unchanged.
- `ColumnCount` and `IsDeferred` are asked straight after the open and must answer from the first batch, including an empty one: existing cases.

## Tests

Put the new cases in `PGSQLStatementSavepointTest` or a sibling fixture named `PGSQL...`, driving `PostgreSQLConnection` directly with `CursorLocation = Server`. The reproduction: open `select 1 / (100000 - n) from generate_series(1, 100000) as n`, read one row, close. Today the close raises the division by zero; it must not. The existing `FailedAfterTheLastRowRead` case uses `connection.Open`, so it stays on the plain path and keeps its answer.

`LivePGSQLDeviceTest.ALostBrowseConnectionDoesNotCostTheProgramItsTransaction` finds the connection to end by `state = ''active''`, meaning one still sending rows. That connection is now `idle in transaction`. Change that word in its setup and its remark; its assertions stay. Confirmed to pass with the prototype. It then also pins that the device asks for a cursor, because a plain statement would be `active` and never be found.

A live server without Docker: `initdb` a trust-authenticated cluster from `C:\Program Files\PostgreSQL\16\bin` on a spare port and set `DATAPHOR_TEST_PGSQL`. When swapping assemblies by hand, note that `PGSQLConnection`'s is also in the layout's `bin/`, and that copy is the one loaded.

## TODO

- Add the cursor to `PostgreSQLCommand` (`InternalOpen`, the fetch, a `DotNetCursor` descendant) and the open-cursor flag to `PostgreSQLConnection`
- Set `CursorLocation` in `SQLDeviceCursor.AcquireConnection`
- Write the tests above and correct the setup of the lost-browse-connection case
- Run the join again at 10,000 outer rows and rewrite the `NOTE:` at `ShouldMerge` in `JoinNodes.cs`: the search now beats the sorted copy on PostgreSQL too (the copy was 11.5 s and 150 MB), so its choice stands. Its figures for a key several rows share are not affected by this ticket unless measured to be
- Add the design, briefly, to `docs/architecture/devices/postgresql-device.md` (702 words of 1,500) and run `python tools/docs-size-check/check_size.py`
- Add a migration note to `the-postgresql-device.md` (3,625 words of 4,000): faster searches and first pages; no parallel plan for a table result; the server's log and `pg_stat_activity` show `declare`/`fetch`, and an open browse as `idle in transaction`, which `idle_in_transaction_session_timeout` can end. `Look for`: `idle_in_transaction_session_timeout`, `pg_stat_activity`. Run `python tools/docs-migration-notes/check_notes.py`
- Update the case counts for the changed fixtures in `AGENTS.md`
- Build `Dataphor.slnx`, then run `PGSQLStatementSavepointTest`, `LivePGSQLDeviceTest` and `PGSQLStore*` against a live server, `PGSQLDeviceTranslationGoldenTests` (no golden should change), and `LiveDeviceTest` against LocalDB for the `SQLDeviceCursor` line. They are independent and can run side by side
