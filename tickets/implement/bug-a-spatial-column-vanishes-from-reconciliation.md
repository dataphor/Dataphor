description: When Dataphor adopts a table that a SQL Server database already holds, a column of one of SQL Server's three built-in object types - the two map-and-shape types and the tree-position type - is silently left out, and unlike every other column the device cannot use, it is not reported as left out either. The deployment is told nothing and sees a table with a column missing.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md
difficulty: medium
repro: verified
----
## The defect

The SQL Server device promises that a column it cannot map is **named** as left out - in the server log and in the `Storage.ExcludedColumns` tag on the table variable it builds. That promise was the whole of `bug-mssql-device-drops-datetime2-columns`, and it holds for `datetime2`, `datetimeoffset` and `xml`. It does not hold for `geography`, `geometry` and `hierarchyid`: a column of one of those three never reaches the check that would exclude it, because the device's catalog query returns no row for it at all.

The cause is one join, in `MSSQLDevice.GetDeviceTablesExpression` (`libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs`). The query selects two type names per column - `st`, the column's own type, and `snt`, the system type behind it, which is what the device's column filter and type map are keyed on - and it finds `snt` with an **inner** join:

- the `sys.*` shape (SQL Server 9 and above): `join sys.types as snt on snt.user_type_id = st.system_type_id`
- the pre-9 compatibility-view shape: `join systypes as snt on st.xtype = snt.xusertype`

Those three types are implemented as assemblies inside SQL Server, and SQL Server gives all three the same system type id, 240, which is **not itself any type's user type id**. So the join finds nothing, the inner join drops the whole row, and the column is not excluded - it is invisible.

## What was measured

SQL Server 2016 LocalDB (13.1.4001.0), 2026-12-18, over `dbo.geo_probe` - a table holding `int` (primary key), `geography`, `geometry`, `hierarchyid`, `nvarchar(30)`, `sysname`, a user-defined alias of `varchar(17)`, `varbinary(max)`, `nvarchar(max)`, `xml` and `timestamp` columns - with the device's own two join shapes run against it:

| Join | Rows | geography, geometry, hierarchyid | a sysname column resolves as |
|---|---|---|---|
| today, `sys.*` and pre-9 alike | 8 of 11 | **absent** | `nvarchar` |
| `left join` with `coalesce(snt.name, st.name)` | 11 of 11 | present, each as its own name | `nvarchar` |
| the 2016 branch's shape, `case when st.user_type_id > 256 then ...` | 11 of 11 | present | **`sysname`** |

The ids behind it, read from `sys.types`: `hierarchyid` 128/240, `geometry` 129/240, `geography` 130/240 (user type id / system type id), each with `is_assembly_type` set; `sysname` 256/231; a user-defined alias 257/167. No row has user type id 240, which is why the inner join finds nothing.

The third row is why this ticket does not carry the 2016 branch's fix. That shape switches on the user type id being above 256, which is true of a user-defined alias type and false of `sysname` - so a `sysname` column stops resolving as `nvarchar` and starts resolving as `sysname`, a name the device's filter does not know, and such a column would newly be dropped. The `left join` plus `coalesce` shape changes **nothing but** the three missing rows, measured on both query shapes.

## What to change

Make `snt` optional and fall back to the column's own type name when there is none: a `left join` in both query shapes, with `coalesce(snt.name, st.name)` wherever the query reads `snt.name`. That is three places in each shape - the `NativeDomainName` column, the `Length` case expression (which halves the length of an `nchar` or `nvarchar` column) and the `IsDeferred` case expression (`text`, `ntext`, `image`).

Nothing else changes. `IsValidDomainName` does not name `geography`, `geometry` or `hierarchyid`, so all three now arrive and are excluded by the path that already reports an exclusion. The fix is in the query, not in the mapping: this ticket adds no type map and no D4 type. Making the two map-and-shape types usable is `feat-sql-server-spatial-types`, which waits on this.

Fix both shapes even though the supported minimum is SQL Server 2022 and the pre-9 shape can no longer be reached by a supported server: the two are one query written twice, and leaving half of a measured defect in the file is how the next reader concludes the other half was deliberate.

## Edge cases and interactions

- **A table whose key includes one of these three columns.** Cannot arise: SQL Server refuses such a column as an index key outright - *Column 'geog' in table '#g' is of a type that is invalid for use as a key column in an index or statistics*, measured. So the column can sit beside a key but never in one, and `GetDeviceIndexesExpression` is untouched: it joins on index columns, not on types. By inspection against that measured error.
- **A keyless table holding one of these three columns.** It has an excluded column now where before it had none, so `AnImposedKeyWouldCoverPartOfTheTable` becomes true and `CreateDeviceTableInServer` refuses the table instead of adopting it with a key that does not cover it. That is what that method's own remarks require, and it is a **change** from today, where such a table adopts with the column silently gone and a key the read does not make true. It belongs in the migration note as the point of the fix, not as a regression. Cover it in the live case below if a keyless variant is cheap to add; otherwise by inspection against those remarks, and say which you did.
- **A table with a key, holding one of these three columns.** Adopts, minus the column, with the column named in `Storage.ExcludedColumns` and in the log. This is the live case.
- **`sysname`, user-defined alias types, `nvarchar`, `nchar`.** The whole risk of the change is that it disturbs how a column that resolves today resolves tomorrow. Pinned by the measurement above and by the `DeviceColumnTypeMappingTests` cases, which cover every name both switches know.
- **Length and deferral for the three new rows.** SQL Server reports max length -1 for `geography` and `geometry` and 892 for `hierarchyid`, and none of the three is `nchar`, `nvarchar`, `text`, `ntext` or `image`, so neither case expression touches their row - and all three are excluded before any of it is read. By inspection.
- **Two tables in different schemas with the same name, and a column of a type whose name is used twice.** Unaffected: the fallback reads `st.name`, the row the query already joined through `sc.user_type_id`, so it cannot introduce a second row for a column. By inspection.
- **PostgreSQL.** Its device builds its own catalog query and is not touched here. The parallel question for PostGIS is `feat-postgis-spatial-columns`.
- **The two other open tickets over this query** - `bug-mssql-device-catalog-queries-send-single-byte-name-literals` (the `N` prefix on name literals) and `feat-mssql-datetime2-column-mapping` - change different parts of it and neither conflicts. Do not fold either in.

## Tests

- **`tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs`**: add `ColumnTypeCase.Excluded("geography")`, `Excluded("geometry")` and `Excluded("hierarchyid")` to the SQL Server list, beside the `datetime2`, `datetimeoffset` and `xml` cases. They pass before the change as well as after - they pin the in-process half of the contract, that the device has no mapping for the three names and takes no column of them, which is exactly the record `feat-sql-server-spatial-types` later flips for two of the three. Three lines in an existing table-driven fixture.
- **`tests/DAE.Server.Tests/LiveDeviceTest.cs`**: the reproduction, `TheDeviceLeavesASpatialColumnOutAndSaysSo`, gated on `DATAPHOR_TEST_MSSQL` like its neighbours. Modelled line for line on `LivePGSQLDeviceTest.TheDeviceLeavesABooleanColumnOutAndSaysSo`: create the table on the server with `SQLDevice.SQLExecute`, reconcile that one table by name, find the table variable, assert the other columns are on it and that `Storage.ExcludedColumns` names the spatial column **and its SQL Server type** - the tag's content, not its presence, for the reason that case records. Before the fix the tag is absent and the column is simply gone.
- The MSSQL fixture has none of the three helpers that case needs (`ReconcileOneTable`, `FindReconciledTableVar`, `DropTheTable`); they exist only in `LivePGSQLDeviceTest`. Hoist them somewhere both fixtures share rather than copying about a hundred lines into a second file. If that turns out to be larger than it looks, copy them and say so in the handoff - but look first.
- Nothing else. The join is not wiring: it decides whether a column exists at all, and both halves above are behaviour rather than registration.

## Documentation

- **Migration note**, in the same commit: `docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md`, which already carries the `datetime2` entry this one is the sibling of. Say that a table holding a `geography`, `geometry` or `hierarchyid` column now names that column as excluded instead of dropping it silently, and that a **keyless** such table is now refused rather than adopted with a key over the columns that remain. The `Look for` cell names the literal strings a deployment would find in its own schema: `geography`, `geometry`, `hierarchyid`. Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- **No architecture page.** `docs/architecture/devices.md` already states the reconciliation contract and this restores it rather than changing it. It is also 1,488 words against the 1,500-word cap (measured 2026-12-18 with `tools/docs-size-check`), so text that is not owed does not go there.

## TODO

- Reproduce the measurement table above before changing anything: `sqllocaldb start MSSQLLocalDB`, create the probe table, run both join shapes over it. The fix is only correct because the `sysname` row is unchanged, so see that for yourself.
- Change both query shapes in `GetDeviceTablesExpression` to a `left join` with `coalesce(snt.name, st.name)` at all three `snt.name` sites, and extend the method's remarks to say why `snt` is optional - naming the 240 family and the `sysname` trap, so the next reader does not tidy it back to an inner join.
- Add the three `Excluded` cases to `DeviceColumnTypeMappingTests`.
- Hoist the three reconciliation helpers so both live fixtures reach them, then add `TheDeviceLeavesASpatialColumnOutAndSaysSo` to `LiveDeviceTest`.
- Add the migration-note entry and run the notes checker.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: the two fixtures by name (`DeviceColumnTypeMappingTests`, `LiveDeviceTest`, plus `LivePGSQLDeviceTest` if the helpers moved) and the MSSQL translation goldens, which share the device file. Name the filters in the handoff. The live case reports as ignored unless `DATAPHOR_TEST_MSSQL` names a server; say whether you set it and against what.
