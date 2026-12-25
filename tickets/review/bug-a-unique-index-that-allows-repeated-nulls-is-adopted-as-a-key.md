description: When Dataphor adopts an existing PostgreSQL or SQL Server table it no longer treats a set of columns as identifying one row when several rows can share it, so changing or deleting one of those rows now reaches only that row.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs, tests/DAE.Server.Tests/DeviceAdoptedKeyProbe.cs, tests/DAE.Server.Tests/DeviceNilKeyProbe.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/TestEnvironment.cs, docs/architecture/devices/the-key-an-adopted-table-gets.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md
difficulty: hard
repro: verified
severity: corruption
likelihood: unusual
----
# A unique index that does not cover every row is not a D4 key

## What changed

`docs/architecture/devices/the-key-an-adopted-table-gets.md` is the new page for the design. In short, when a device adopts a table it did not create:

- a PostgreSQL unique index over a nullable column becomes a sparse key, unless it is declared `nulls not distinct`;
- a unique index with a `where` clause, a disabled one (SQL Server) or an invalid one (PostgreSQL) is left out, logged, and listed in `Storage.ExcludedKeys` as `<index> (does not cover every row)`;
- a table left with no dense key (one that is not sparse) gets the key of all its columns, or is refused with 126126 where that key could not cover the table. The message names the index and the column;
- there is one key for each set of columns, and a dense one replaces a sparse one;
- the rule for `select distinct` is one method, `SQLDevice.MustReadDistinct`, which all three `Retrieve` translations call;
- `ReconcileTable` does not take a sparse and a dense key over the same columns for a difference;
- columns an index only includes are no longer part of a key or an order, and PostgreSQL reads the direction of each column rather than the first one's.

Both index queries return two more columns, `IsPartial` and `NullsAreDistinct`. They are optional, so a deployment's own `DeviceIndexesExpression` with seven columns works as before.

## Where this differs from the plan

- The ticket's `ca.attnum <= i.indnkeyatts` is an error before PostgreSQL 11. The query reads the column through `to_jsonb(i)`, as it does `indnullsnotdistinct`, and falls back to `indnatts`.
- The warning about a sparse key is logged when the table is adopted, not whenever the catalog is read, because the device also reads the indexes of its own tables each time. The warning about an index that is left out is still logged at every read, as the one about a missing column always was.
- **A defect met on the way is fixed here (K90).** An indexed materialized view stopped the reconciliation of the whole PostgreSQL database with *Object "..." not found*. An index of a table the device has not read is now passed by.
- The plan says a wrong rule in `ReconcileTable` would change the database at every reconciliation. It would only change what `DeviceReconciliationScript` returns: `Reconcile` never alters a table that is already in the database, in 3.1 or now. The comments and documents say it that way, and the question is in `blocked/` (below).

## Tests

All live; `DeviceAdoptedKeyProbe` holds the shapes both fixtures share.

| Case | Fixture | What it verifies |
|---|---|---|
| `AChangeToAnAdoptedTableReachesOneRow` | both | The reproduction: one row updated and one deleted under each kind of index, the others unchanged. The first table also holds a repeated row, which is read once, so it covers `distinct` with a sparse key beside the imposed one |
| `AnAdoptedTableGetsAKeyThatIsTrueOfItsRows` | both | The keys, orders and excluded indexes of each shape: 7 on SQL Server, 8 on PostgreSQL 13, 10 on 15 and later |
| `AnAdoptedTableWithNoTrueKeyIsRefused` | both | The refusal, naming the index and the `text` column |
| `AKeyTheDeviceCreatedOverANilableColumnIsLeftAsItIs` | PostgreSQL | An empty `DeviceReconciliationScript`, and unchanged keys after `Reconcile`, for a table the device created |
| `AnIndexedMaterializedViewDoesNotStopAReconciliation` | PostgreSQL | K90 |

The three shared cases and the materialized view case fail on the code before this ticket. The other passes there, because it guards against a mistake in this change: it fails with any one of the three `ReconcileTable` rules taken out. The first case fails with the old `distinct` rule.

## What was run

- After the last change to code, comments aside: `FullyQualifiedName~.LivePGSQLDeviceTest` on PostgreSQL 16.2 (43 passed, the corpus roll-up skipped as always); `FullyQualifiedName~.LiveDeviceTest|FullyQualifiedName~MSSQLVersionMatrixTest` on SQL Server 2016 LocalDB (42 passed, 1 skipped); `FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~UnindexedJoinTest|FullyQualifiedName~RegisteredClassInventoryTest` (30 passed, no golden changed). The adoption and reconciliation cases were run again on the final build, and on PostgreSQL 13.
- The whole PostgreSQL fixture on version 13, before the K90 fix: 40 passed and 2 failed, `AConnectionLostAtAnInnerRollbackCostsTheOuterTransaction` and `ALostBrowseConnectionDoesNotCostTheProgramItsTransaction`. They call a form of `pg_terminate_backend` that arrived with version 14, they fail without this change too, and 14 is the oldest version supported.
- By hand, one process for each step: the adopted keys survive a restart on PostgreSQL 16; a D4 reference to a sparse key compiles; on SQL Server, a declared key whose index was replaced by one with a `where` clause appears in `DeviceReconciliationScript` as a `create unique index`.
- Every check in `docs.yml`, and the path check.

## Known gaps

- Measured on SQL Server 2016 and PostgreSQL 13 and 16 only. The branch for SQL Server 2005, which has no `has_filter`, was not run.
- That a second `(1, nil)` is accepted and a second `(1, 1)` refused on PostgreSQL was measured while planning; no test holds it.
- Where the sparse key covers every column of the table, the imposed key replaces it and nothing is logged. The keys are right.
- `DeviceReconciliationScript` still replaces a unique index with a plain one where D4 declares a sparse key and the database's index is unique. The plan keeps that.
- No test uses a seven-column `DeviceIndexesExpression`; the guard on `ColumnCount` was only read.

## Filed on the way

- `bug-a-postgresql-device-adopts-no-foreign-keys` (backlog): no foreign key of a PostgreSQL database becomes a D4 reference. The plan's note that one "still reconciles into a D4 reference: measured without an error" is half right: there is no error, and there is no reference either, before or after this change.
- `bug-a-reconciliation-never-changes-a-table-the-database-already-has` (blocked, for the owner): whether `Reconcile` should change an existing table, as the Developer's Guide says it does.
