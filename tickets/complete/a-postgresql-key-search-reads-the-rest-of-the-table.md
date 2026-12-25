description: Looking up one row of a large PostgreSQL table by its key made the database send every row that sorts after it. Queries are now read in small batches that grow, so such a lookup costs only the rows it uses.
architecture: docs/architecture/devices/postgresql-device.md
files: libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLServerCursor.cs, libraries/SQLDevice/Source/SQLDeviceCursor.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, tests/DAE.Server.Tests/PGSQLServerCursorTest.cs, tests/DAE.Server.Tests/PGSQLStatementSavepointTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/postgresql-device.md, docs/migration-notes/devices-and-connections/the-postgresql-device.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
repro: verified
difficulty: medium
----
# Read a PostgreSQL query through a server-side cursor, in batches that grow

## What changed

Inside a transaction, a command that asks for `SQLCursorLocation.Server` now sends `declare DAECursor no scroll cursor for <statement>;fetch forward 20 from DAECursor` in one trip, then fetches twice as many rows each time, up to 10,000. A batch that comes back short is the end.

- `PostgreSQLCommand.UsesServerCursor` decides, `InternalOpen` opens, `FetchFromServerCursor` reads the next batch. The accepted loss of parallel plans is a `NOTE:` there.
- `PostgreSQLServerCursor` (new, a `DotNetCursor`) moves from batch to batch.
- `PostgreSQLConnection` remembers a cursor the server still has (`_isServerCursorOpen`) and closes it in the text `RunStatement` puts in front of the next statement. `StatementPrefix` builds that text for the close and the statement savepoint together.
- `SQLDeviceCursor.AcquireConnection` asks for `Server`. That sets it for every connection class: SQL Server already chose it for a select, and the others do not read it. `CatalogDeviceTable` already asked, so catalog queries over the PostgreSQL store changed too.

## Two differences from the plan

**A connection that sets `Max Auto Prepare` keeps the plain statement.** The plan did not foresee this. That Npgsql setting can reach a device through `ConnectionParameters`. The driver then prepares a text it has seen often enough and stops asking for its columns, and the text of a fetch is the same for every cursor. Measured on Npgsql 10.0.4: the next cursor with other columns failed with *Row's number of columns (2) differs from the row description's (1)*, and the connection was lost. Giving each fetch a text of its own was rejected, because `pg_stat_statements` is documented to key such statements by their text before PostgreSQL 16 and would fill up (from knowledge of that extension, not measured).

**The server computes a whole batch before it sends any of it.** The plan's edge cases assumed the rows before a bad one in the same batch would arrive. They do not: a row the server cannot compute at position 30 fails the read of row 21, and one in the first 20 fails the open. It is in the architecture page and the migration note.

## Measured

2026-12-25, PostgreSQL 16.2 on the same machine, Debug, 200,000-row table keyed on text.

- Left join, 10,000 outer rows: 8.0 s whole process and 89 MB peak, twice. Before, it was stopped after 150 s; a sorted copy took 11.5 s and 150 MB. So the choice at `ShouldMerge` in `JoinNodes.cs` stands, and its `NOTE:` has the new figures. The same process reading one row takes 2.1 s.
- Reading all 200,000 rows: 3.0 s whole process, as before.
- A query for one row, through the connection class: 0.19 to 0.22 ms plain, 0.20 to 0.25 ms through the cursor, three rounds of 5,000.

Not measured again: the figures in that `NOTE:` for a key several rows share, the cap of 10,000, and anything over a network.

## Tests

New fixture `PGSQLServerCursorTest`, 15 cases, through the connection class:

- `EveryRowIsReadOnce`: 0, 1, 19, 20, 21, 60 and 30,000 rows, in order, and `Next` after the end sends nothing (read from `query_start` in `pg_stat_activity`).
- `RowsPastTheBatchAreNeverReached`: the reproduction. A division by zero in row 100,000 is not reported after one row is read and the cursor closed.
- `ADriverThatPreparesStatementsReadsEachQuerysOwnColumns`: the `Max Auto Prepare` defect above.
- `TheNextStatementClosesTheCursor`: with and without statement savepoints.
- `ACallersSavepointLosesNoCursor`: a caller's savepoint released or rolled back, with a cursor left open before it, and with another left open inside it.

`PGSQLStatementSavepointTest`, 17 cases to 29: two new mishaps (a bad row in the first batch and in a later one), and every mishap is also run after a cursor closed before its end.

`LivePGSQLDeviceTest.ALostBrowseConnectionDoesNotCostTheProgramItsTransaction`: only the word that finds the connection changed, `active` to `idle in transaction`, and its remark. It now also fails if the device stops asking for a cursor.

Each rule was checked by breaking it in a copy of the library outside the tree, eight faults in all: the plain path, automatic preparation, a statement never sent, a rollback to a caller's savepoint, setting one, the prefix after a failure, no savepoints, and one fetch too many. Each fails at least one case. The first version of the savepoint case missed one of them and was corrected.

## Review findings

The implementation was read first from the diff of `ticket(implement): a-postgresql-key-search-reads-the-rest-of-the-table`, then run. **No defect was found and no code, test or document was changed.** No ticket was filed.

### Checked by reading

- **When the connection believes a cursor is open.** `_isServerCursorOpen` was followed through begin, commit, rollback, setting, releasing and rolling back a caller's savepoint, a failed statement with and without statement savepoints, and a described-only command. `InternalSetSavepoint` closes the cursor first, so a cursor is always later than every caller's savepoint, which is what makes clearing the flag on a rollback right. Keeping it on a release is also right.
- **Every statement starts with no cursor of ours open**, because the close is first in the text. So nothing a statement does on the server can meet the cursor or remove it unnoticed.
- **The other connection classes.** Only the SQL Server and PostgreSQL ones read `CursorLocation`. The SQL Server one already chose `Server` for any text beginning with `select`, and `SQLDeviceCursor` only sends what `EmitSelectStatement` writes, which always does. Nothing changes there.
- **How long an open cursor stays.** A browse connection is committed and disposed when its cursor is released, and a catalog query's connection is disposed, so neither keeps a cursor or its snapshot open while idle. The program's own connection keeps one until its next statement or the end of its transaction.
- **Tests.** Each case covers a contract of its own; none was cut. None was added: that the close comes before the next statement's own work is already shown by `TheNextStatementClosesTheCursor`, whose count is itself that next statement.
- **Source and documents.** Line endings and byte-order marks match the neighbouring files. The architecture page, both migration notes, their index lines, the `NOTE:` in `JoinNodes.cs` and the case counts in `AGENTS.md` (15 and 29) agree with the code. `nested-transactions.md` is still right as it stands. The pages on the PostgreSQL device and connection libraries say nothing about how rows are read.

### Checked by running

What the handoff had by inspection only, or not at all, was run by a throwaway program over the connection class on PostgreSQL 16.2, with and without statement savepoints. All of it worked:

- `drop table`, `alter table` and `truncate` straight after a part-read cursor over that table.
- A `for update` select with an order and with `;` and quotes inside a literal.
- One command opened twice, with a parameter, read past its first batch.
- The columns described from a later batch, the same as from a plain statement.
- Rows deleted by another connection while the cursor is open: all 500 are still read.
- A timeout in a later batch: undoes only the query with savepoints, costs the transaction without.
- A transaction begun again after a commit or a rollback that left a cursor open.

A server keeping its catalog in PostgreSQL was also run, because no test does that: it read all 1,718 objects through the cursor in growing batches, in order, with no error in the server's log.

### Noticed and left alone

- Asking a `PostgreSQLServerCursor` for another row after a batch has failed reports a null reference inside a `ConnectionException`, not the server's error again. Nothing here does that: `SQLDeviceCursor` refuses with its own error first, and the server's error has already been reported. No `NOTE:` was added, because the outcome is still an error and never a wrong answer.
- The loss of parallel plans is an accepted tradeoff with a `NOTE:` in `PostgreSQLCommand`. Its condition for looking again has not been met.

### Tests run (Debug, PostgreSQL 16.2 and SQL Server 2016 LocalDB)

One ring wider than the implement stage, once, as five parts side by side, 3 m 23 s for the longest:

| Filter | Result |
|---|---|
| `PGSQLServerCursorTest`, `PGSQLStatementSavepointTest`, `PGSQLStore` | 60 passed |
| `LivePGSQLDeviceTest` | 38 passed; the corpus case matched its recorded failures and shows as Skipped |
| `.LiveDeviceTest` | 29 passed; the corpus case likewise |
| `DeviceTranslationGoldenTests`, `LostTransactionTest` and the SQL Server store, parameter, spatial, discarded-transaction and version fixtures | 96 passed |
| `Name~Transaction` (the transaction scripts and fixtures) | 131 passed, 4 skipped as recorded in the manifest |

`dotnet build Dataphor.slnx`: no errors. `check_notes.py`, `check_size.py`, `check_links.py` and `check_paths.py`: no findings, and the last now covers the two new source files.

Not covered: a Release build, which CI makes; anything over a network; and the timings in the handoff, which were not measured again.
