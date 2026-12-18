description: When Dataphor adopts a SQL Server table holding a column of one of the server's three built-in object types - the two map-and-shape types and the tree-position type - it now says that it left the column out, where before the column simply vanished with nothing anywhere recording it. Which columns are adopted did not change.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
repro: verified
----
# A spatial column is reported as left out instead of vanishing - implemented

The SQL Server device's reconciliation promises that a column it cannot map is **named** as left out, in the server log and in the reconciled table variable's `Storage.ExcludedColumns` tag. That promise held for `datetime2`, `datetimeoffset` and `xml`, and not for `geography`, `geometry` and `hierarchyid`: a column of one of those three never reached the filter that would exclude it, because the device's catalog query returned no row for it. Five lines of SQL now return the row, and the existing exclusion path reports it. Nothing about which columns a device adopts changed.

## What is in the product

**One join, in both shapes of `MSSQLDevice.GetDeviceTablesExpression`.** The query reads two type names per column: `st`, the column's own type, and `snt`, the system type behind it, which is the name both `ShouldIncludeColumn` and `FindScalarType` are keyed on. `snt` was found with an inner join on the system type's id. SQL Server implements `geography`, `geometry` and `hierarchyid` as assemblies and gives all three the same system type id, 240, which is not itself any type's user type id - so the join matched nothing and the whole row was discarded. The join is a `left join` now in both shapes (the `sys.*` one for SQL Server 9 and above, and the `systypes` compatibility-view one below it), and all three reads of `snt.name` are `coalesce(snt.name, st.name)`: the `NativeDomainName` column, the `Length` case expression that halves an `nchar` or `nvarchar` length, and the `IsDeferred` case expression. No type map and no D4 type were added - `ShouldIncludeColumn` names none of the three, so each such column now arrives and is excluded by the path that reports every other unmappable column.

**The method's remarks gained two paragraphs**: why `snt` is optional, with the measured ids, and why the fallback is `coalesce` and not a test on `st.user_type_id`. The second exists so that the next reader does not "simplify" it into the shape that costs a column (see *What the measurement actually said* below).

**Nothing else changed.** No D4 semantics, no class name, no file format, no error code, no WCF contract, no port, no on-disk layout. Both query shapes were changed even though the supported minimum is SQL Server 2022 and the pre-9 shape is unreachable from a supported server, for the reason the implement ticket gave: the two are one query written twice.

## What the measurement actually said

The implement ticket's measurement table was reproduced before anything was changed, against **SQL Server 2016 LocalDB (13.0.4001.0, Express Edition), 2026-12-18**, over an eleven-column probe table (`int` primary key, `geography`, `geometry`, `hierarchyid`, `nvarchar(30)`, `sysname`, a user-defined alias of `varchar(17)`, `varbinary(max)`, `nvarchar(max)`, `xml`, `timestamp`) with both of the device's own join shapes run against it by hand.

| Join | Rows | geography, geometry, hierarchyid | a `sysname` column | a user-defined alias column |
|---|---|---|---|---|
| today, `sys.*` and pre-9 alike | 8 of 11 | **absent** | `nvarchar` | `varchar` |
| `left join` with `coalesce(snt.name, st.name)` | 11 of 11 | present, each as its own name | `nvarchar` | `varchar` |
| `case when st.user_type_id >= 256 ...` | 11 of 11 | present | **`sysname`** | **`shortalias`** |
| `case when st.user_type_id > 256 ...` | 11 of 11 | present | `nvarchar` | **`shortalias`** |

The ids, read off `sys.types`: `hierarchyid` 128/240, `geometry` 129/240, `geography` 130/240 (user type id / system type id), each with `is_assembly_type` set; `sysname` 256/231; the alias 257/167. No row has user type id 240, which is why the inner join found nothing. The ticket's claim that the `coalesce` shape changes **nothing but** the three missing rows is confirmed on both query shapes.

**One correction to the ticket, which strengthens rather than weakens its conclusion.** The ticket's third row attributes the `sysname` regression to "the 2016 branch's shape, `case when st.user_type_id > 256 then ...`". With the boundary spelled `> 256` a `sysname` column (user type id exactly 256) is *unaffected*; it is at `>= 256` that `sysname` flips. What flips at **both** boundaries is a column of a user-defined alias type, which starts resolving as the alias's own name rather than the underlying type's. Either way the point the ticket was making holds, and now holds for one more column shape: that family of fix drops a column the device maps today. It is also worth saying plainly that the `user_type_id` test does not fix this defect on its own - the three assembly types' ids are 128 to 130, so they take the `snt` arm, which is the arm that is empty for them. Both boundaries are recorded in the method's remarks.

## Tests

Two changes, no new fixture, no hoisted helper.

- **`tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs` - the reproduction.** `MatrixTypes`, the table this fixture creates on the server for the device to adopt, gained a `geography`, a `geometry` and a `hierarchyid` column, and `ExpectedColumns` gained an entry for each marked as not reconciling. Those entries are read twice: `ReconcilesAPreExistingSchema` asserts the columns do not reach the table variable (true before the fix as well), and `NamesTheColumnsItLeftOut` asserts through `ColumnsExpectedToBeExcluded` that the table variable **names** them - which is the half that failed. Verified as a reproduction by reverting the `sys.*` join to an inner join, rebuilding and rerunning: `NamesTheColumnsItLeftOut` fails with *the tag does not name the columns the device left out; it reads "DateTime2Column datetime2, DateTimeOffsetColumn datetimeoffset"*. With the fix the tag reads `DateTime2Column datetime2, DateTimeOffsetColumn datetimeoffset, GeographyColumn geography, GeometryColumn geometry, HierarchyIdColumn hierarchyid`.
- **`tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs` - the in-process half.** `ColumnTypeCase.Excluded("geography")`, `Excluded("geometry")` and `Excluded("hierarchyid")` in the SQL Server list. These pass before the fix as well as after, and that is what they are for: they pin that the device has no mapping for the three names and takes no column of them, which is the record `feat-sql-server-spatial-types` later flips for two of them.

**The implement ticket asked for the live case in `LiveDeviceTest`, modelled on `LivePGSQLDeviceTest.TheDeviceLeavesABooleanColumnOutAndSaysSo`, with three reconciliation helpers hoisted somewhere both fixtures could reach. That is not what was done, and the reviewer should weigh the substitution.** The ticket told the implementer to look before hoisting, and looking turned up a fixture the ticket's `files:` does not name: `MSSQLVersionMatrixTest` is the SQL Server device's live *reconciliation* pass, it creates a pre-existing schema on the server for the device to adopt, and `NamesTheColumnsItLeftOut` already asserts the `Storage.ExcludedColumns` tag against an expected set. It is also the only fixture in the tree that references `GetDeviceTablesExpression` at all - the comment at that assertion is what pins the *previous* fix to this same join. PostgreSQL has no equivalent fixture, which is why `LivePGSQLDeviceTest` had to grow its own helpers. So the reproduction is six lines in the fixture that owns the question, rather than about a hundred lines of hoisted helper plus a sixty-line case in a fixture whose subject is the device-coverage corpus. If the reviewer disagrees, the hoist is still available and nothing here blocks it.

**The keyless-table consequence is covered by inspection, not by a new test, and this is the gap worth looking at.** A table with no unique index of its own that holds one of these three columns now has an excluded column where it had none, so `AnImposedKeyWouldCoverPartOfTheTable` becomes true and `CreateDeviceTableInServer` refuses the table instead of adopting it with a key over a projection. That is what that predicate's own remarks require, and the predicate is in the shared `SQLDevice`, not in either device - it is already held by `LivePGSQLDeviceTest.TheDeviceRefusesATableWithAnExcludedColumnAndNoKeyOfItsOwn` and by the keyless entry on `docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md`, which states it for both SQL devices. A SQL Server variant would exercise the same shared code a second time, which is why none was added; the cost of the choice is that nothing proves this device reaches that predicate with a spatial column in particular. Adding one to `MSSQLVersionMatrixTest` is not free: that fixture reconciles the whole device once in its setup and `ReconcilesAPreExistingSchema` asserts `Reconcile` reported **no** errors, so a refused table there changes what an existing assertion means.

**Checked by inspection, as the implement ticket directed:**

- *A key cannot include one of these three columns.* SQL Server refuses such a column as an index key column outright, so `GetDeviceIndexesExpression` needs nothing - it joins on index columns, not on types. Confirmed against the measured error the ticket quotes rather than re-measured.
- *Length and deferral for the three new rows.* Measured: `geography` and `geometry` report max length -1 and `hierarchyid` 892, and none of the three is `nchar`, `nvarchar`, `text`, `ntext` or `image`, so neither case expression touches their row - and all three are excluded before any of it is read.
- *Two tables in different schemas with the same name, or a type name used twice.* The fallback reads `st.name`, the row the query already joined through the column's own `user_type_id`, so it cannot introduce a second row for a column.
- *PostgreSQL.* Untouched; its device builds its own catalog query.
- *The two other open tickets over this query* - `bug-mssql-device-catalog-queries-send-single-byte-name-literals` and `feat-mssql-datetime2-column-mapping` - change different parts of it. Neither was folded in and neither conflicts.

## Documentation

**Migration note**, same commit: a `done` entry on `docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md`, beside the `datetime2` and `boolean` entries it is the sibling of, with its page assignment in `tools/docs-migration-notes/pages.tsv` (key `69e380b7ea9c`). It says that such a column is now named as excluded instead of dropped silently, that **which** columns a device adopts did not change, that a keyless such table is now refused (linking the keyless entry rather than restating it), and that no column resolving correctly today resolves differently. The `Look for` cell is `geography`, `geometry`, `hierarchyid` - the literal type names a deployment would find in its own schema. `python tools/docs-migration-notes/check_notes.py` reports 381 entries on 41 pages, 0 errors.

The entry's `What to do` cell gives the view remedy and it was **measured**, not inferred: on the same server and date, a view selecting `shape.STAsText()` for a `geometry` column and `cast(hier as nvarchar(100))` for a `hierarchyid` reports both columns as `nvarchar`, which the device adopts as a D4 `String`, and read `POINT (3 4)` and `/1/2/` back; an update through that view failed with SQL Server error 4406, *Update or insert of view or function failed because it contains a derived or constant field*.

**No architecture page.** `docs/architecture/devices.md` already states the reconciliation contract and this restores it rather than changing it; the page is 1,488 words against the 1,500-word cap (re-measured 2026-12-18), so text that is not owed does not go there.

## What was run

`dotnet build Dataphor.slnx` - 0 errors.

```
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests"
```

86 passed, 0 failed, 0 skipped, 12 s. `MSSQLVersionMatrixTest` ran live rather than reporting as ignored - `sqllocaldb start MSSQLLocalDB` first, against the 2016 LocalDB above, database collation `SQL_Latin1_General_CP1_CI_AS`; the `Storage.ExcludedColumns` line quoted earlier is from that run at `--logger "console;verbosity=normal"`. `MSSQLDeviceTranslationGoldenTests` is in the set because it shares the device file.

```
DATAPHOR_TEST_MSSQL=... dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest"
```

12 passed, 1 skipped (`TheDeviceCoverageCorpusRunsAgainstTheServer`, which reports its roll-up as a warning by design), 1 m 42 s. Run because the device-coverage corpus drives the file that changed, even though the corpus creates its own tables and never reaches the catalog query.

Also run: `python tools/docs-migration-notes/check_notes.py` (0 errors), `python tools/docs-size-check/check_size.py` (72 files, 0 over the limit), `python tools/docs-link-check/check_links.py --index-coverage` (4,409 links, 0 errors).

Not run, and left to the review stage to widen as its rules say: the rest of `tests/DAE.Server.Tests`, the coverage scripts, and the part commands. No pre-existing failure was met, and `tickets/.pre-existing-error.md` was not written.

## For the reviewer

- **The substitution of `MSSQLVersionMatrixTest` for the hoist into `LiveDeviceTest`** is the one deliberate departure from the ticket. The argument is above; it is a judgement about where the behaviour belongs, not a shortcut around the work.
- **The keyless-table arm has no SQL Server test**, by the reasoning above. If the reviewer wants one, the honest place is a second table in `MSSQLVersionMatrixTest` and a relaxation of `ReconcilesAPreExistingSchema`'s no-errors assertion, which is a change to an existing assertion's meaning and should be weighed as such.
- **The pre-9 query shape is unreachable from any supported server** and is changed anyway. Nothing tests it, and nothing can.
- **No temporary artifact was left behind.** The LocalDB probe database (`DataphorGeoProbe`) was dropped; `DataphorCoverageScripts`, `DataphorDeviceCoverage`, `DataphorDeviceCoverageCaseSensitive` and `DataphorVersionMatrix` are the suite's own. The one log written is `tickets/.logs/bug-a-spatial-column-vanishes-from-reconciliation.test.log`, which the pruner ages out.
- **Source hygiene**: tabs, CRLF and byte-order-mark state are as each file had them; the diff is 87 added and 14 removed lines over five files, with no reformatting.
