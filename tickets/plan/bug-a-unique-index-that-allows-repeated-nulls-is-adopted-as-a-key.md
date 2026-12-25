description: When Dataphor adopts an existing PostgreSQL or SQL Server table it can treat a set of columns as identifying one row when several rows share it, so changing or deleting one of those rows changes or deletes all of them.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/architecture/devices/postgresql-device.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md
difficulty: hard
repro: verified
severity: corruption
likelihood: unusual
----
# A unique index that does not cover every row is not a D4 key

Two kinds of index are adopted as a key and are not one: a PostgreSQL unique index over a nullable column, and, on both servers, a unique index with a `where` clause.

In a PostgreSQL unique index two nulls are different by default, so `unique (a, b)` accepts any number of rows with the same `a` and no `b`. In a D4 key a nil is one value, and a second such row is refused. Reconciliation adopts the index as an ordinary key all the same, and the table variable then claims something its rows do not satisfy.

## Measured

2026-12-25 on PostgreSQL 16. The table is `adt (a integer not null, b integer null, v integer not null, t text null, unique (a, b))`, holding `(1, 1, 1)`, `(1, null, 2)` and `(1, null, 3)`. It is adopted with `key { a, b }`, and D4 reads all three rows. With the correction in `bug-a-change-to-a-device-row-whose-key-has-a-nil-does-nothing` tried out, `update adt set { v := 50 } where v = 2` changed both rows with no `b`.

Without that correction the update changes neither row, so today this fault is hidden by the other one. A delete goes by the same condition and was not run.

Measured the same day in the review of that correction, which has now landed, through `dataphor d4 run --in-process`. In each case `update ... where v = 2` was meant for one row:

| Server | Table and index | Rows | Adopted with | After `set { v := 50 }` |
|---|---|---|---|---|
| SQL Server 2016 LocalDB | `unique (a, b) where b is not null` | `(1, 1, 1)`, `(1, null, 2)`, `(1, null, 3)` | `key { a, b }` | both rows with no `b` changed |
| PostgreSQL 16 | the same | the same | `key { a, b }` | both rows with no `b` changed |
| PostgreSQL 16 | `unique (a) where v > 100` | `(1, 1)`, `(1, 2)` | `key { a }` | both rows changed |

The last case has no null in it, so it was wrong before the correction too. `where b is not null` is the usual way to let a SQL Server unique index repeat a null, so the SQL Server case is not a rare one.

## Expected

- A change to one row never reaches another.
- An index PostgreSQL holds to nulls being equal (`nulls not distinct`, version 15 and later) can still be adopted as a key, and so can one whose columns are all `not null`.
- A table that can no longer be given its key, or is given a different one, is reported the way the reconciliation reports its other losses.
- A unique index with a `where` clause is not adopted as a key, on either server.
- SQL Server treats nulls as equal in a unique index with no `where` clause, so nothing changes for one of those.

## Bearing on the design

- D4 already has a key that leaves nils out of its uniqueness: a *sparse* key (`DAE.IsSparse`). It is close to what such an index promises. It is never the key a row is found by, so a table with no other key would still need one.
- A table with no unique index is given a key of all its columns, and is read with `select distinct`. That works where every column can be compared, and refuses the table where one cannot, as with a deferred `text` column. The table measured above has one.
- Which key an adopted table gets is something existing applications see. If no choice keeps them working, it is a question for `blocked/`.
- Both devices read indexes with a query of their own (`GetDeviceIndexesExpression`), and neither asks whether an index has a `where` clause: `sys.indexes.has_filter` on SQL Server (2008 and later), `pg_index.indpred` on PostgreSQL. Leaving such an index out does not settle what key the table gets instead, which is the question above.
- The same queries take the columns an index only *carries* (`include (...)`) for columns of its key. Measured on SQL Server: `unique (a) include (c)` is adopted as `key { c, a }`. On PostgreSQL that is by reading only. That key is true but too wide: it holds a column that need not identify the row and may be nilable. It is the same query, so correct it here.
