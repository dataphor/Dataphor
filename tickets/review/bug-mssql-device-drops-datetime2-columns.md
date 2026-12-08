description: When Dataphor read the shape of a SQL database it was pointed at, it left out any column whose type it did not recognise and said nothing, so the Dataphor view of that table was quietly missing columns. It now names every column it left out, in the server log and on the table itself.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, docs/users-guide/dataphor-service.md, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What was built

A SQL device whose reconciliation reads the tables already in its database asks itself, per column, whether it knows that column's SQL type (`SQLDevice.ShouldIncludeColumn`). A column it does not know was left out of the D4 table variable with nothing said about it. It is now reported twice over, in `SQLDevice.GetDeviceTables`:

- **One warning per excluded column in the instance log**, through `plan.ServerProcess.ServerSession.Server.LogMessage(LogEntryType.Warning, ...)`, naming the device, the SQL schema and table, the column, its native type and the table variable that does not have it.
- **A `Storage.ExcludedColumns` tag on the reconciled table variable**, one entry per excluded column as `<native column name> <native type>`, entries separated by a comma and a space. Added only where something was excluded, so a schema the device maps entirely reconciles to exactly the table variable it did before. Static and not inherited, like the `Storage.Name` and `Storage.Schema` tags beside it.

The exclusion is still not an error, deliberately, and the implement ticket's reasoning for that stands: `Device.GetDeviceCatalog` runs outside the per-object `try`/`catch` that builds `Reconcile`'s error list, and `CheckReconcile` rethrows `errors[0]`, so raising would take a deployment that today works with the column absent and stop it using *any* table variable on the device.

**No type mapping was added.** `datetime2` and `datetimeoffset` still do not reconcile. The commented-out `//case "datetime2"` lines in `MSSQLDevice.ShouldIncludeColumn` and `FindScalarType` are replaced by comments saying why uncommenting them is not the fix (`MSSQLDateTime` truncates to whole seconds and floors at 1753-01-01; every `DateTime` operator the device registers is translated against `datetime`; D4 has no time-zone-aware type) and naming `feat-mssql-datetime2-column-mapping`. The two 2008 `TODO` blocks in `MSSQLTypes.cs` now name that ticket too.

## The defect found along the way, and fixed here

Running the new assertion failed on a third excluded column that should not have been there:

```
the tag does not name the columns the device left out; it reads
"DateTime2Column datetime2, DateTimeOffsetColumn datetimeoffset, NVarcharColumn sysname".
```

`MSSQLDevice.GetDeviceTablesExpression`'s `sys.*` query joined each column's own type to its system type with `join sys.types as snt on st.system_type_id = snt.system_type_id`, which matches **every** type sharing that system type — so every `nvarchar` column came back twice, once as `nvarchar` and once as `sysname`, and a column of a user-defined alias type (`create type ... from varchar(10)`) likewise. Measured directly against the test database: nine rows for an eight-column table, `NVarcharColumn` twice.

Only one of the two rows ever became a column (`nvarchar` passes the filter, `sysname` does not), so the defect was invisible while a rejected column was dropped silently — and became a *wrong report* the moment the exclusion was named. Fixed to `join sys.types as snt on snt.user_type_id = st.system_type_id`, which is what the pre-SQL-Server-9 branch of the same query has always done (`st.xtype = snt.xusertype`). Verified: eight rows for eight columns, same native types and lengths. **No reconciled table variable changes** — the duplicate row never produced a column.

Its reproduction is the new tag assertion in `ReconcilesAPreExistingSchema` (no separate test; the assertion fails with `NVarcharColumn sysname` present), and a comment there says so by name so a later reader does not take it for an unrelated check.

## Tests

| Test | What it verifies |
|---|---|
| `ReconcilesAPreExistingSchema` (extended) | The reconciled table variable carries `Storage.ExcludedColumns`; its entries have the `<name> <native type>` shape; the names it holds are exactly the columns `ExpectedColumns` says are excluded. Also the reproduction of the `sys.types` join defect above. |
| `ATableWithNothingExcludedCarriesNoReport` (new) | A table of nothing but mapped types (`MatrixMappedTypes`, created by the fixture's setup) reconciles with all three of its columns and **no** `Storage.ExcludedColumns` tag — the "add the tag only when something was excluded" half of the change, which is what keeps an unaffected deployment unaffected. |

The expected excluded set is derived from `ExpectedColumns` (the entries whose D4 type is null) rather than written out a second time, as the ticket asked. The native type spellings are stated once, in `CreateTheTable`; the assertion checks each entry *has* a native type rather than which one, so changing the table drives both halves.

`ExpectedColumns`' remarks were rewritten: the two null entries now record a documented limitation that points at `feat-mssql-datetime2-column-mapping`, not a defect this ticket owns. Its entries are unchanged.

**The second test is beyond the two test changes the implement ticket specified** — it was added because "add the tag only when something was excluded" is a stated requirement of the ticket and was otherwise untested. Cut it if you disagree.

### What was run

Built first: `dotnet build Dataphor.slnx` — 0 errors.

```
sqllocaldb start MSSQLLocalDB
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~LiveDeviceTest"
```

**15 passed, 1 skipped, 0 failed**, 27 s. SQL Server 2016 LocalDB (13.0.4001.0), Express Edition, `SQL_Latin1_General_CP1_CI_AS`.

The skip is `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer`'s PostgreSQL case, which needs `DATAPHOR_TEST_PGSQL`; its SQL Server case **did** run and reported its own recorded known failure (`test-pre-3-1-scripts-policy`, `TestDevice0000018638`) as a warning, which NUnit reports to VSTest as a skip. That is the pre-existing state, unchanged by this ticket. No pre-existing failure surfaced, so no `tickets/.pre-existing-error.md` was written.

What the fixture reported:

```
MatrixTypes reconciled on SQL Server 13.0.4001.0 as:
  Id -> System.Integer
  DateTimeColumn -> System.DateTime
  DateColumn -> System.Date
  TimeColumn -> System.Time
  VarcharColumn -> System.String Storage.Length 30
  NVarcharColumn -> System.String Storage.Length 60
Storage.ExcludedColumns: DateTime2Column datetime2, DateTimeOffsetColumn datetimeoffset
```

The log half was verified separately, by re-running the fixture with `DATAPHOR_TEST_LOGGING=1` (which is what turns the test server's engine log on) and reading the instance log it kept:

```
2026/12/08 13:45:43.5527 Warning: Device "MSSQLDevice.MatrixDevice" excluded column "DateTime2Column" of native type "datetime2" from the reconciliation of table "dbo.MatrixTypes", so table variable "MSSQLDevice.dbo.MatrixTypes" does not have it.
2026/12/08 13:45:43.5529 Warning: Device "MSSQLDevice.MatrixDevice" excluded column "DateTimeOffsetColumn" of native type "datetimeoffset" from the reconciliation of table "dbo.MatrixTypes", so table variable "MSSQLDevice.dbo.MatrixTypes" does not have it.
```

Two warnings, one per column, and no `sysname` warning. That log-reading step is **not** part of the automated suite — nothing in the fixture reads the log file.

## Documentation

- `docs/users-guide/dataphor-service.md`, under "Adopting a schema the device did not create": the paragraph no longer says the exclusion happens "with nothing said about it". It says the two types still do not reconcile, that the same is true of any type the device does not map (a user-defined type, `hierarchyid`, `geography`, `sql_variant`, `xml`), that every excluded column is now named in the log and in the `Storage.ExcludedColumns` tag, that a fully-mapped table gets no tag, and that a schema needing such a column can expose it through a view that casts it. The trailing "both of these are defects" sentence was re-pointed: the `nvarchar` length half is still a defect (`bug-mssql-device-text-columns-lose-characters` owns it), the unmapped types are now a stated limitation with the reason given.
- `docs/migration-notes/devices-and-connections.md`: one entry, covering the new log warnings, the new tag, and the `sys.types` join fix. `Look for` is `` `reconciliation`, `Reconcile`, `MSSQLDevice.MSSQLDevice`, `PostgreSQLDevice.PostgreSQLDevice` ``, with a line added to `tools/docs-migration-notes/pages.tsv` (key `9f79345ef1ea`). `python tools/docs-migration-notes/check_notes.py` → 280 entries on 23 pages, 0 errors. `python tools/docs-size-check/check_size.py` → 47 files, 0 over the limit.

**This departs from the implement ticket**, which specified the `nothing literal - <how to tell instead>` form for that cell on the grounds that an application mentions none of this. It does: an affected application's D4 contains the `reconciliation` keyword (the grammar forces it where reconciliation settings are written at all — `Keywords.Reconciliation`), and a deployment script calling the operator contains `Reconcile`. `tools/docs-migration-notes/README.md` wants the strings an application's author actually wrote in preference to a prose fallback, so real terms were used. Reverse it if you read the rule the other way.

## Tripwires parked

- `libraries/SQLDevice/Source/SQLDevice.cs`, in `ReportExcludedColumn` — `NOTE:` saying the tag's value grows with the number of excluded columns in one table, that the per-column detail is in the log either way, and that the answer to a table wide enough for the value to be unwieldy is to cap the tag and leave the log as the full record.

## Where to look hardest

- **The warnings appear more widely than the tag does.** `GetDeviceCatalog` calls `GetDeviceTables` whatever the reconciliation master is, so the log warnings are produced by a server-mastered reconciliation and by the `DeviceReconciliationScript` paths too; the tag is only persisted where the master is the device, that being the path that carries the table variable into the server catalog. So a deployment running `Reconcile(device)` against a database holding tables Dataphor has no interest in will see warnings for those tables' unmapped columns. That is stated in the migration-notes entry and is a deliberate choice (the log is per-column and cheap; a reconciliation is a rare act). Judge whether it is the right one.
- **Nothing guards against a duplicate row from a custom `DeviceTablesExpression`.** With the join fixed there is no known source of duplicates, but `DeviceTablesExpression` is a settable device attribute and `ShouldIncludeColumn` is virtual, so a custom device could still produce a row that is rejected for a column that also reconciled — and the report would then name a column that is present. Nothing checks the excluded name against `columns`. Deliberately not added: the report says what the filter rejected, which is literally true of that row, and a guard would hide the next query defect the way this one was hidden. Worth a second opinion.
- **No offline test of the reporting.** The whole fixture is ignored unless `DATAPHOR_TEST_MSSQL` names a server; CI supplies LocalDB, so the assertions are real in CI but not in a local run without one. `GetDeviceTables` needs a cursor over the device's own catalog query and the SQL recorder's canned cursor answers one integer column by design. `debt-offline-device-reconciliation-tests` in `backlog/` owns making that path testable; it was not attempted here.
- **The PostgreSQL device goes through the same changed base method and was not exercised live.** `PGSQLDeviceTranslationGoldenTests` passed (offline translation only), and no test puts the PostgreSQL device in a reconciliation-master configuration. No PostgreSQL server was available to this run. `bug-pgsql-device-drops-its-own-column-types` is the ticket for that device's own case lists and was deliberately not touched.
- `ReportExcludedColumn` is `protected` rather than `private`, so a device overriding `GetDeviceTables` wholesale can call it. That is a new member on a public extension surface; it adds nothing a custom extension can break on, so no migration-notes entry of its own.
- Source hygiene was checked per file rather than assumed: `MSSQLTypes.cs` and `MSSQLVersionMatrixTest.cs` keep their byte-order marks, `SQLDevice.cs` and `MSSQLDevice.cs` have none, all files are CRLF throughout, and `MSSQLDevice.cs`'s mixed tab/space indentation was matched at each insertion point.
