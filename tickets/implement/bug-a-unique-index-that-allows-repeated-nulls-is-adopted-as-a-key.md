description: When Dataphor adopts an existing PostgreSQL or SQL Server table it can treat a set of columns as identifying one row when several rows share it, so changing or deleting one of those rows changes or deletes all of them.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/architecture/devices.md, docs/README.md, docs/reference/tags.md, docs/reference/libraries/SQLDevice.md, docs/reference/libraries/MSSQLDevice.md, docs/users-guide/dataphor-service.md, docs/developers-guide/storage-integration-architecture.md, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: hard
repro: verified
severity: corruption
likelihood: unusual
----
# A unique index that does not cover every row is not a D4 key

A device whose reconciliation master is the device reads the unique indexes of a table it did not create and makes each one a D4 key. Two kinds of index do not promise what a D4 key promises, which is that no two rows agree on its columns, a nil counting as one value:

- a PostgreSQL unique index over a nullable column. PostgreSQL holds two nulls to be different unless the index says `nulls not distinct` (version 15 and later), so `unique (a, b)` accepts any number of rows with the same `a` and no `b`.
- on either server, a unique index the server does not hold every row to: one with a `where` clause, a disabled one (SQL Server) or an invalid one (PostgreSQL, left by a failed `create index concurrently`).

The device finds the row to change by its key, so a change to one of those rows changes them all.

## The design

**A PostgreSQL unique index over a nullable column becomes a sparse key** (`DAE.IsSparse = "true"`). The two rules are the same rule: a sparse key is enforced only among rows with a value in every column of it, and so is the index. The engine goes on refusing a real duplicate with its own message, and a D4 reference to those columns still compiles (`Compiler.CompileCreateReferenceStatement` accepts any key, sparse or not). The engine never finds a row by a sparse key.

**A unique index that does not hold every row is left out**, logged, and named in `Storage.ExcludedKeys`, on both servers. It does not become an order either: with `master = server` or `both`, `ReconcileTable` drops from the database an order the D4 table does not have.

**A table left with no key that is not sparse is treated as one with no unique index**, which is settled behaviour: it gets the key over all its columns (`Storage.IsImposedKey`) and is read with `select distinct`, or it is refused with error 126126 where it holds a deferred or an excluded column. The owner decided on 2026-12-17 to refuse a table that can be given no true key, over adopting it with a warning, and not to carry existing catalogs forward (`device-adopted-key-leaves-out-deferred-columns`). That decision covers this case, so there is no question for `blocked/`. The refusal has to name the index as well as the deferred column, because the remedy is to change the index or make the column `not null`.

**No two keys over the same columns.** Where a dense (not sparse) key covers exactly the columns of a sparse one, keep only the dense one. It happens where the imposed key covers a table that has no columns outside the index, and where a PostgreSQL table has both a `nulls distinct` and a `nulls not distinct` index over the same columns.

### What the index query returns

`DeviceIndexesExpression` is a device setting, so a deployment's own query may return the seven columns documented today. Add two **optional** columns, read only where `cursor.ColumnCount` says they are there, each 0 where absent:

| Column | Meaning |
|---|---|
| `IsPartial` | 1 where the server does not hold every row of the table to a unique index |
| `NullsAreDistinct` | 1 where rows with a null in the index are exempt from it |

SQL Server, only in the branch for version 9 and later: `case when si.has_filter = 1 or si.is_disabled = 1 then 1 else 0 end`, and `0`. `has_filter` arrived with version 10, so version 9 has to leave it out. Add `and sik.key_ordinal > 0`, which drops the columns an index only carries.

PostgreSQL: `case when i.indpred is not null or not i.indisvalid then 1 else 0 end`, and `case when coalesce(to_jsonb(i) ->> 'indnullsnotdistinct', 'false') = 'true' then 0 else 1 end`. `pg_index.indnullsnotdistinct` does not exist before version 15 and naming it there is an error; going through `to_jsonb` works on every version and does not depend on `ShouldDetermineVersion`. Join `pg_attribute` with `ca.attnum <= i.indnkeyatts` to drop the carried columns. `IsNilable` on the table variable's own columns says which are nullable, so the query need not.

`IsPartial` matters only for a unique index. A non-unique one is adopted as an order whatever its `where` clause, as today.

### The PostgreSQL direction of a descending column

The same query answers `IsDescending` from `i.indoption[0]=3` for every column, so it gives them all the first column's direction, and misses `desc nulls last`. Measured: an index on `(a asc, b desc)` is adopted as `order { a asc, b asc }`; SQL Server adopts it correctly. Use `(i.indoption[ca.attnum - 1] & 1) = 1`, checked in SQL on versions 13 and 16 for `(a asc, b desc)` and `(b desc, a)`.

### Reconciling a table that is already in the catalog

A table Dataphor created on PostgreSQL with `key { A, B }`, `B` nilable, has an ordinary unique index, which now reads back as a sparse key. `ReconcileTable` compares keys with `Key.Equals`, which includes sparseness, so without a rule it finds a difference that is not one. Measured with `DeviceReconciliationScript` over such a table: nothing today, and `drop index "UIDX_M_A_B"; create unique index "UIDX_M_A_B" ...` with the change and no rule. That would rebuild the index at every reconciliation, and fail where a constraint owns the index.

- Creating keys: skip a source key where the target has a key over the same columns, except where the source's is sparse, the target's is dense and `ReconcileOptions.ShouldDropKeys` is set. That exception is today's behaviour, and replaces a unique index with a plain one.
- Dropping keys: skip a sparse target key where the source has a dense key over the same columns.
- Never add an imposed key to a target that has a dense key which is not itself imposed. Otherwise `master = device` or `both` adds a key of every column to the table above.

A table variable already adopted with the false key keeps it, as the page's other entries say of theirs: drop it and reconcile again.

### `select distinct` is decided in three places

`SQLRetrieve` in `SQLOperators.cs`, and its overrides in `MSSQLOperators.cs` (line 100) and `PostgreSQLOperators.cs` (line 106), each ask for `Keys.Count == 1 && Keys[0]` is imposed. A table with a sparse key and an imposed one has two keys, so none of the three would send `distinct` and the imposed key would be false. Put the rule in one method the three call: some key is imposed, and every key that is not sparse is imposed.

`GetDeviceCatalog` and `CreateDeviceTableInServer` test `Keys.Count == 0`; both have to ask whether there is a key that is not sparse.

## What was measured

2026-12-25, with a throwaway prototype, through `dataphor d4 run --in-process`, on PostgreSQL 16 and 13 and SQL Server 2016 LocalDB. Each step was a separate process over the saved catalog, so the keys below also survived a restart. On SQL Server the first three indexes carried `where b is not null`.

| Table | Today | PostgreSQL, prototype | SQL Server, prototype |
|---|---|---|---|
| `a, b null, v, unique (a, b)` | `key { a, b }` | sparse `{ a, b }`, imposed `{ a, b, v }` | imposed `{ a, b, v }` |
| the same with a `text` column | `key { a, b }` | refused, 126126 | refused, 126126 |
| `id` primary key, `unique (a, b)` | both keys | `{ id }`, sparse `{ a, b }` | `{ id }` |
| `a, v`, `unique (a) where v > 100` | `key { a }` | imposed `{ a, v }` | imposed `{ a, v }` |
| `unique (a, b)` with nulls equal (`nulls not distinct`; on SQL Server any plain one) | `key { a, b }` | unchanged | unchanged |
| `unique (a, b)`, both `not null` | `key { a, b }` | unchanged | unchanged |
| `unique (a) include (c)` | `{ a, c }` on both servers | `{ a }` | `{ a }` |
| a disabled `unique (a)` | `key { a }` | - | imposed `{ a, v }` |

`update ... set { v := 50 } where v = 2` changed two rows today and one with the prototype, for the first and fourth tables on both servers. A second whole-device reconciliation reported nothing but the refused table. On PostgreSQL, inserting a second `(1, 1)` was still refused by the engine, and another `(1, nil)` was accepted, which the engine refuses today. On SQL Server the duplicate is now refused by the server's message instead of the engine's.

Not measured: a delete; `distinct` on a table with both keys (the prototype changed only one of the three places); the two exceptions in the key-creating rule.

## Edge cases & interactions

- Three keys can meet on one table (dense, sparse, imposed). Cover the two-key read with a duplicate row in the table: without `distinct` the row reads twice. *Test.*
- Every column of the table is in the sparse key, so the imposed key has the same columns: one key, not two. *Test, as a row of the shapes case.*
- A partial index that is also over an excluded column is reported once. *Inspection: the report is behind `shouldIncludeIndex`.*
- `GetDeviceIndexes` starts an index in two copied blocks, one for a new table and one for a new index. Both need the new flags; making them one method is the way not to miss one. *Inspection.*
- A deployment's own seven-column `DeviceIndexesExpression` behaves as it does today. *Inspection of the `ColumnCount` guard.*
- A foreign key to a PostgreSQL unique index over a nullable column still reconciles into a D4 reference: measured without an error. SQL Server and PostgreSQL both refuse a foreign key to a partial index, so none is lost there. A D4 reference a script declares to the columns of a partial index stops compiling (105136): *migration note.*
- The server's declared key over columns where the database has only a partial unique index: with `master = server` or `both` the device now creates the real index, and reports an error row where the name is taken or the rows do not allow it. Intended; say so in the migration note.
- `ReportExcludedIndex` says *table variable has no column*, which is not the reason for a partial index. It needs its own words, in the log and in the tag entry, for example `t4_a (does not cover every row)`.
- A sparse key replacing a dense one is logged as a warning too, since the table is given a different key. The key itself carries `Storage.Name` and `DAE.IsSparse`, so it needs no tag.
- The refusal text: `WhyTheDeviceCanHoldNoKey` names the sparse keys by `Storage.Name`, with the reason. The PostgreSQL refusal measured above named only the `text` column.
- `bug-a-column-added-later-makes-an-adopted-tables-key-wrong` (backlog) works in `ReconcileTable` too. The rule about imposed keys leaves a target whose only key is imposed as it is today, so as not to settle that ticket here.

## Tests

Live, since only a server's catalog shows this. Follow the shared-probe pattern of `DeviceNilKeyProbe`, so that both fixtures use one set of shapes:

- The reproduction, on both servers: the first and fourth tables, one row updated and one deleted, and the other rows as they were.
- The keys each shape in the table above is adopted with, one case per server, plus `(a asc, b desc)` adopting as that order. The `nulls not distinct` row only where the server is version 15 or later.
- The refusal of the table with a `text` column, its message naming the index and the column.
- `DeviceReconciliationScript` is empty for a table the PostgreSQL device created with a nilable key column. Give the D4 table a `Storage.Name` tag so that the device recognises its own table without a `Schema` setting.

The device translation goldens cover the ordinary imposed-key table (`DML.Insert.ImposedKey`) and must not change.

## TODO

- Add the two columns to both index queries, with the carried columns and the PostgreSQL direction corrected.
- Read them in `GetDeviceIndexes`: sparse key, or report and leave out. Update the result-set description at the top of `SQLDevice.cs`.
- Change the two "has a key" tests, the one-key-per-column-set rule and the refusal text.
- Put the `distinct` rule in one method and call it from all three `Retrieve` translations.
- Change the key loops of `ReconcileTable`.
- Write the tests; run them with `DATAPHOR_TEST_PGSQL` and `DATAPHOR_TEST_MSSQL` set, plus the device goldens and the existing reconciliation cases of both live fixtures.
- Documentation. `docs/architecture/devices.md` is at 1,489 of its 1,500 words, so move its paragraph on the key an adopted table gets to a page of its own under `docs/architecture/devices/`, add this there, and link it from `devices.md` and `docs/README.md`. Update `ExcludedKeys` in `docs/reference/tags.md`, `DeviceIndexesExpression` in the two library pages, and the adoption text in the user's and developer's guides.
- Migration note: a new entry on `the-key-an-adopted-table-gets.md`, and correct the advice at the end of its last two entries, which says the device adopts such an index as a key. Look for `DAE.IsSparse`, `Storage.ExcludedKeys`, `126126`, `DeviceIndexesExpression`.
- Record the defect as the next number in `docs/modernization-plan/known-defects.md` (K88 was the last), and re-measure the live fixtures' case counts in `AGENTS.md`.
