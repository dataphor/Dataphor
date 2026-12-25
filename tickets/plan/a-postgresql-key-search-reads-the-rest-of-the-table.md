description: Looking up one row of a large PostgreSQL table by its key makes the database send every row that sorts after it, so joining Dataphor's own data to such a table can take minutes where SQL Server takes seconds.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/postgresql-device.md
files: src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/Server/Connection/DotNetCursor.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs
repro: verified
----
# A key search on PostgreSQL reads every row after the key

To find a row by key in a table a device holds, the engine asks for the rows at or after that key, in key order, takes the first, and closes the cursor. On SQL Server the statement runs through a server cursor (`sp_cursoropen`, in `MSSQLCommand`), so only the rows fetched are sent. The PostgreSQL connection class runs it as a plain statement with no row limit: the server sends the whole remainder of the table, and closing the reader waits for it.

## Measurement

2026-12-25, one run each, Debug, whole-process time, a 200,000-row table keyed on text, PostgreSQL 16.2 and SQL Server 2016 LocalDB both on the same machine. The join is an in-memory table left joined to the device's, one search per outer row.

| Outer rows | SQL Server | PostgreSQL |
|---|---|---|
| 500 | 3.4 s | 41.1 s |
| 10,000 | 9.3 s | stopped after 150 s |

A run with no join takes about 4 s of that. The statement, run in `psql`, is `select "S","V" from "L1" where "S" >= $1 order by "S" asc`. It uses the index, and takes about 200 ms from the start of the table and 1 ms near its end.

## Why it matters now

Any join that searches a PostgreSQL table has always paid this. `engine-algorithms-assume-a-devices-order-is-their-own` adds to them: an outer join on a text key used to be merged, which took 5.7 s for the 10,000-row case and lost rows, and is now searched. The figures are in the `NOTE:` at `ShouldMerge` in `JoinNodes.cs`, which says to measure again once this lands.

A browse behind a form makes the same request at every restart, so opening a page near the start of a large table reads the table. That is by reading, not measured.

## What is wanted

Finding a row by key, and showing the first page of a browse, costs what the rows used cost and not what the table holds. The number of rows a browse will want is not known when it is opened, so a fixed limit alone does not serve both. Reading through a server-side cursor in batches, as the SQL Server connection class does, and a limit on the exact-key search alone are two candidates. PostgreSQL closes a declared cursor at the end of the transaction, and an error inside a transaction has consequences the connection class already handles with savepoints (`PostgreSQLConnection.RunStatement`); a design has to hold with both. The rows returned, their sequence and the isolation they are read at must not change.
