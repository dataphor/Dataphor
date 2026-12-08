description: When Dataphor read the shape of a SQL database it was pointed at, it left out any column whose type it did not recognise and said nothing, so the Dataphor view of that table was quietly missing columns. It now names every column it left out, in the server log and on the table itself.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, docs/users-guide/dataphor-service.md, docs/developers-guide/storage-integration-architecture.md, docs/reference/tags.md, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What landed

A SQL device whose reconciliation reads the tables already in its database asks itself, per column, whether it knows that column's SQL type (`SQLDevice.ShouldIncludeColumn`). A column it does not know was left out of the D4 table variable with nothing said about it. It is now reported twice over, from `SQLDevice.GetDeviceTables`:

- **One warning per excluded column in the instance log**, naming the device, the SQL schema and table, the column, its native type and the table variable that does not have it.
- **A `Storage.ExcludedColumns` tag on the reconciled table variable**, one entry per excluded column as `<native column name> <native type>`, entries separated by a comma and a space. Added only where something was excluded, so a schema the device maps entirely reconciles to exactly the table variable it did before. Static and not inherited, like the `Storage.Name` and `Storage.Schema` tags beside it.

The exclusion is deliberately still not an error: `Device.GetDeviceCatalog` runs outside the per-object `try`/`catch` that builds `Reconcile`'s error list, and `CheckReconcile` rethrows `errors[0]`, so raising would stop a deployment that works today with the column absent from using *any* table variable on the device.

No type mapping was added - `datetime2` and `datetimeoffset` still do not reconcile, and the commented-out cases in `MSSQLDevice` are replaced by comments saying why uncommenting them is not the fix (`MSSQLDateTime.ToScalar` truncates to whole seconds and the type floors at 1753-01-01; every `DateTime` operator the device registers is translated against `datetime`; D4 has no time-zone-aware type) and naming `feat-mssql-datetime2-column-mapping`.

One defect was found and fixed while building it: `MSSQLDevice.GetDeviceTablesExpression`'s `sys.*` query joined each column's type to its system type with `st.system_type_id = snt.system_type_id`, which matches every type sharing that system type - so every `nvarchar` column came back twice, once as `nvarchar` and once as `sysname`, and a column of a user-defined alias type likewise. Only one of the two rows ever became a column, so no reconciled table variable changes, but the rejected row became a *wrong report* the moment the exclusion was named. Fixed to `snt.user_type_id = st.system_type_id`, which is what the pre-SQL-Server-9 branch of the same query has always done.

The implement-stage work is the commit `ticket(implement): bug-mssql-device-drops-datetime2-columns`; the review-stage fixes below are in this ticket's own commit.

## Review findings

The implement-stage diff was read before its handoff. Reviewed for correctness, single-purpose, DRY, resource cleanup, error handling, type safety, source hygiene, test value and documentation currency.

### Fixed in this pass

- **The new tag was undocumented in the tag reference.** `docs/reference/tags.md` carries one entry per metadata tag, `Storage.Deferred`, `Storage.Name`, `Storage.Schema` and `Storage.ShouldReconcile` among them, and `Storage.ExcludedColumns` was not in it. Added, alphabetically among the Storage tags, with its value shape, what it is applicable on, that a fully-mapped table carries no tag, and that nothing in the server reads it back.
- **The storage-integration guide said the opposite of what the code does.** `docs/developers-guide/storage-integration-architecture.md` said of an imported table's columns "If a data type cannot be reconciled, an appropriate error will be given" - which is exactly what this ticket's subject contradicts, and was false before this ticket too. Replaced with what happens: the column is left out, the import proceeds, the exclusion is reported in the log and in the tag, and a view that casts the column is the way to bring it into Dataphor.
- **Both user-facing docs implied the tag and the log are interchangeable; they are not.** The tag travels on the table variable the reconciliation builds, so it reaches the catalog only where the reconciliation *creates* the server's table variable. `Device.ReconcileTable` (via `SQLDevice`'s override) brings an existing table variable's columns, keys and orders up to date and never its metadata - read from the code, not measured - so a table variable a deployment reconciled before this release does not acquire the tag when it is reconciled again, and for those the log is the whole report. Stated in `docs/users-guide/dataphor-service.md`, in the migration-notes entry (whose "read the log **or** the tag" advice was the misleading half), in the new `tags.md` entry, and in `ReportExcludedColumn`'s remarks. The migration-notes entry was re-keyed in `tools/docs-migration-notes/pages.tsv` accordingly.
- **The users-guide attributed the sub-second truncation to the `datetime` type.** `datetime` holds milliseconds; it is the device's `MSSQLDateTime.ToScalar` that truncates the value it reads to whole seconds. Re-pointed at the mapping.
- **The invariant the fixed join violated was not written down.** The `GetDeviceTablesExpression` contract at the top of `SQLDevice.cs` documents the result's columns and ordering but never said *one row per column* - and `DeviceTablesExpression` is a settable device attribute, so a custom query can break it the same way the built-in one did. Added to that contract, with the consequence named (a second row for a column already read is reported as excluded, of a table variable that has it). This is the class-level answer to the handoff's "nothing guards against a duplicate row": the contract, not a runtime guard, which would hide the next query defect the way this one was hidden.
- **The test's exclusion-report assertions were bolted onto the type-mapping case.** Split into a case of its own, `NamesTheColumnsItLeftOut`, so a wrong report and a wrong type map fail under their own names; the narrated tag-parsing run and the derivation of the expected set became `ExcludedColumnNames` and `ColumnsExpectedToBeExcluded`; the catalog lookup the three cases now each need became one `ReconciledTableVar` helper instead of three copies of eight lines. No assertion was added, removed or weakened.

### Parked as tripwires, not tickets

- `libraries/SQLDevice/Source/SQLDevice.cs`, at the log call in `ReportExcludedColumn` - `NOTE:` that the warnings are one per excluded column and that `GetDeviceTables` reads the **whole** database when given no table, which is what the `AvailableTables` operator asks for, interactively. So a database holding many tables of unmapped types logs a burst on each such call, and an instance running elevated on Windows writes each warning to the Windows event log too (`Server.LogMessage` does that for every entry type, so existing per-statement information entries already do it - this is not a new channel, only new volume). The note names the two ways out if it ever shows up as noise or as slow. Conditional on scale, so a note and not a ticket.
- Same method, extending the implement stage's note at the tag - a column name holding a comma or a space makes the tag's entries ambiguous to read. Nothing in the server parses the tag and the log names each column separately, so this is a reader's inconvenience on a contrived schema.

### Checked and found sound

- **The join fix changes no reconciled column.** Worked through both shapes: for an `nvarchar` column the old query returned `(st=nvarchar, snt=nvarchar)` and `(st=nvarchar, snt=sysname)`, and inclusion is decided on `snt` - so the included row was always the `nvarchar` one and the `sysname` row was always rejected. Same for a user-defined alias type (`snt` was `varchar` on one row and the alias on the other). A column declared `sysname` now resolves deterministically to `nvarchar` with `Storage.DomainName` = `sysname`, where before it was one of two identical candidates.
- **The report cannot break a reconciliation.** `Engine.LogMessage` is a virtual no-op, `Server.LogMessage` does nothing while `LoggingEnabled` is false and swallows event-log failures, and the tag write is a metadata add. Nothing on the path throws, so a deployment that reconciles today still reconciles.
- **`AddOrUpdate(name, value, true)` is the static-and-not-inherited tag the comment claims**: that overload constructs `new Tag(name, value, false, true)`, matching the `Storage.Name` and `Storage.Schema` tags added beside it.
- **PostgreSQL's catalog query cannot have the duplicate-row defect**: it reads `information_schema.columns` with no self-join, one row per column by construction.
- **No accepted-tradeoff `NOTE:` at any site touched**, so nothing re-litigated a decided call.
- Source hygiene: `SQLDevice.cs` has no byte-order mark and `MSSQLVersionMatrixTest.cs` has one, both unchanged; every edited file is CRLF throughout; the tab-indented code and the space-indented comment blocks were each matched at their insertion points. `SQLDevice.cs` is 5,961 lines (`wc -l`), a pre-existing monolith this ticket grew by 59; there is no source-size gate in this project and no ticket was filed for it.

### Not checked, and why

- **The log half is still not asserted by any test.** The fixture reads the catalog, not the instance log, and the offline path cannot reach `GetDeviceTables` (the SQL recorder's canned cursor answers one integer column by design). `debt-offline-device-reconciliation-tests` in `backlog/` owns making it testable. The implement stage verified the warnings by hand against a real LocalDB and quoted them; that was not re-run here.
- **The PostgreSQL device was not exercised live** - it goes through the same changed base method, but no PostgreSQL server was available to this run, so `LivePGSQLDeviceTest` and the PostgreSQL arm of the device coverage corpus skipped. `PGSQLDeviceTranslationGoldenTests` (offline) passed. `bug-pgsql-device-drops-its-own-column-types`, in `implement/`, is the ticket that will drive that device's case lists and was deliberately left alone.
- **The "an existing table variable does not gain the tag" claim is static**, read from `Device.Reconcile`, `Device.ReconcileTable` and `SQLDevice`'s `ReconcileTable` override (which builds an `AlterTableStatement` of columns, keys and orders and never touches metadata). Confirming it live would mean reconciling the same schema twice, which this fixture deliberately does not do.

### No tickets filed

Nothing cleared the filing bar. Every finding was either fixable in this pass (all of the above), conditional on a scale no deployment has met (the two tripwires), or already owned by a ticket on the board (`debt-offline-device-reconciliation-tests`, `bug-pgsql-device-drops-its-own-column-types`, `feat-mssql-datetime2-column-mapping`, `bug-mssql-device-text-columns-lose-characters`). The one finding that could have become a ticket - making the tag reach a table variable already in the catalog - would mean metadata reconciliation across all devices, a design change whose only beneficiary is a report the log already delivers in full; it is documented as a limitation instead, at the code site and in all three documents a reader would consult.

## Tests

| Test | What it verifies |
|---|---|
| `ReconcilesAPreExistingSchema` | Which columns reach the reconciled table variable, as what D4 type, with what `Storage.Length` - the characterization that was there before, now without the exclusion-report assertions. |
| `NamesTheColumnsItLeftOut` (split out in review) | The table variable carries `Storage.ExcludedColumns`; each entry is a native name followed by a native type; the names are exactly the columns `ExpectedColumns` says are excluded. Also the reproduction of the `sys.types` join defect - it fails with `NVarcharColumn sysname` among the entries. |
| `ATableWithNothingExcludedCarriesNoReport` | A table of nothing but mapped types reconciles with all three columns and **no** tag - the "add the tag only when something was excluded" half, which is what keeps an unaffected deployment unaffected. |

The expected excluded set is derived from `ExpectedColumns` rather than written out a second time; the native type spellings are stated once, in `CreateTheTable`, and the assertion checks each entry *has* a native type rather than which one.

### What was run

Build first: `dotnet build Dataphor.slnx` - 0 errors, both before and after the last comment-only edit.

One run of the device area, one ring wider than the implement stage's set - its four fixtures plus every other device fixture in the project, which is where a regression from a change to the shared `SQLDevice` base would show:

```
sqllocaldb start MSSQLLocalDB
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~MSSQLTextParameterTest|FullyQualifiedName~MSSQLStoreConnectionStringTest|FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~DeviceRequiresAuthenticationTest|FullyQualifiedName~DeferredDeviceStopTest|FullyQualifiedName~MemoryDeviceConcurrencyTest"
```

**46 passed, 4 skipped, 0 failed**, 1 m 05 s, on SQL Server 2016 LocalDB (13.0.4001.0), Express Edition, `SQL_Latin1_General_CP1_CI_AS`. All four skips need `DATAPHOR_TEST_PGSQL`: `LivePGSQLDeviceTest`'s two cases and the PostgreSQL case of the device coverage corpus, twice. No pre-existing failure surfaced, so no `tickets/.pre-existing-error.md` was written.

The matrix fixture was then re-run alone with detailed output, to read what it reported: 5 of 5 passed, and

```
Storage.ExcludedColumns: DateTime2Column datetime2, DateTimeOffsetColumn datetimeoffset
MatrixTypes reconciled on SQL Server 13.0.4001.0 as:
  Id -> System.Integer
  DateTimeColumn -> System.DateTime
  DateColumn -> System.Date
  TimeColumn -> System.Time
  VarcharColumn -> System.String Storage.Length 30
  NVarcharColumn -> System.String Storage.Length 60
```

Two entries, no `sysname`. The one later edit was a comment, so nothing was re-run after it beyond the build. Part commands were not run: the change is confined to two device libraries and one fixture, not to anything every script goes through.

Documentation gates, all green after the edits: `python tools/docs-migration-notes/check_notes.py` - 280 entries on 23 pages, 0 errors; `python tools/docs-size-check/check_size.py` - 47 files, 0 over the limit; `python tools/docs-link-check/check_links.py` - 555 files, 4,185 links, 0 errors.

## Documentation

- `docs/users-guide/dataphor-service.md`, "Adopting a schema the device did not create": the exclusion is no longer described as happening "with nothing said about it"; it names both halves of the report, says a fully-mapped table gets no tag, says the tag reaches only a table variable the reconciliation creates, points at the casting-view workaround, and separates the `nvarchar` length defect (still owned by `bug-mssql-device-text-columns-lose-characters`) from the unmapped types, which are a stated limitation with the reason given.
- `docs/developers-guide/storage-integration-architecture.md`: the reconciliation section no longer claims an unmappable column type raises an error.
- `docs/reference/tags.md`: a `Storage.ExcludedColumns` entry among the Storage tags.
- `docs/migration-notes/devices-and-connections.md`: one entry covering the log warnings, the tag, the tag's reach, and the `sys.types` join fix. `Look for` is `` `reconciliation`, `Reconcile`, `MSSQLDevice.MSSQLDevice`, `PostgreSQLDevice.PostgreSQLDevice` `` - real strings rather than the `nothing literal` form, because an affected application's D4 does contain `reconciliation` wherever reconciliation settings are written (the grammar forces the keyword) and a deployment script calling the operator contains `Reconcile`. Keyed `da4ab07a8afa` in `tools/docs-migration-notes/pages.tsv`.
