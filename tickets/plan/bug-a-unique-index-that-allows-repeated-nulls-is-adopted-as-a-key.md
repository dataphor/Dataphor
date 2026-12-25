description: When Dataphor adopts an existing PostgreSQL table it can treat a set of columns as identifying one row when several rows share it, so changing or deleting one of those rows changes or deletes all of them.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/postgresql-device.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md
difficulty: hard
repro: verified
severity: corruption
likelihood: unusual
----
# A PostgreSQL unique index over a nullable column is not a D4 key

In a PostgreSQL unique index two nulls are different by default, so `unique (a, b)` accepts any number of rows with the same `a` and no `b`. In a D4 key a nil is one value, and a second such row is refused. Reconciliation adopts the index as an ordinary key all the same, and the table variable then claims something its rows do not satisfy.

## Measured

2026-12-25 on PostgreSQL 16. The table is `adt (a integer not null, b integer null, v integer not null, t text null, unique (a, b))`, holding `(1, 1, 1)`, `(1, null, 2)` and `(1, null, 3)`. It is adopted with `key { a, b }`, and D4 reads all three rows. With the correction in `bug-a-change-to-a-device-row-whose-key-has-a-nil-does-nothing` tried out, `update adt set { v := 50 } where v = 2` changed both rows with no `b`.

Without that correction the update changes neither row, so today this fault is hidden by the other one. A delete goes by the same condition and was not run.

## Expected

- A change to one row never reaches another.
- An index PostgreSQL holds to nulls being equal (`nulls not distinct`, version 15 and later) can still be adopted as a key, and so can one whose columns are all `not null`.
- A table that can no longer be given its key, or is given a different one, is reported the way the reconciliation reports its other losses.
- SQL Server treats nulls as equal in a unique index, so nothing changes there.

## Bearing on the design

- D4 already has a key that leaves nils out of its uniqueness: a *sparse* key (`DAE.IsSparse`). It is close to what such an index promises. It is never the key a row is found by, so a table with no other key would still need one.
- A table with no unique index is given a key of all its columns, and is read with `select distinct`. That works where every column can be compared, and refuses the table where one cannot, as with a deferred `text` column. The table measured above has one.
- Which key an adopted table gets is something existing applications see. If no choice keeps them working, it is a question for `blocked/`.
- By reading only, not by running it: the query for indexes (`GetDeviceIndexesExpression`) does not leave out a *partial* unique index, one with a `where` clause. That would be the same false key by another route.
