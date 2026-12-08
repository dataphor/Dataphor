description: When Dataphor reads the shape of a SQL database it was pointed at, it leaves out any column whose type it does not recognise and says nothing about it, so the Dataphor view of that table is quietly missing columns. Make it name every column it left out, in the server log and on the table itself, so a deployment can see what it did not get.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, docs/users-guide/dataphor-service.md, docs/migration-notes/devices-and-connections.md
repro: verified
difficulty: medium
----
## What is wrong

A SQL device in a reconciliation mode whose master is the device reads the tables already in its database and creates a D4 table variable for each. For each column it asks the device whether it knows the column's SQL type, through `ShouldIncludeColumn`, and **a column the device does not know is left out of the table variable with nothing said about it**: `SQLDevice.GetDeviceTables` (`libraries/SQLDevice/Source/SQLDevice.cs`, the `if (ShouldIncludeColumn(...))` at about line 2441) has no else branch. It adds the columns it recognised and goes on to the next row of its query.

The failure is silent and the thing that goes missing is a column. A deployment pointing a device at an existing schema gets a D4 table variable that looks right - the table's name, most of its columns - and cannot see the rest. A form derived from it has no field for the column, a D4 insert leaves the column to the server's default or fails if it has none and is not nullable, and an application reading the table to copy or report on it loses that data with no error anywhere.

Re-verified today, 8 December 2026, at the current head, against SQL Server 2016 LocalDB (13.0.4001.0): `MSSQLVersionMatrixTest` creates an eight-column table on the server through a connection of its own and then reconciles it, and six columns arrive.

```
MatrixTypes reconciled on SQL Server 13.0.4001.0 as:
  Id -> System.Integer
  DateTimeColumn -> System.DateTime
  DateColumn -> System.Date
  TimeColumn -> System.Time
  VarcharColumn -> System.String Storage.Length 30
  NVarcharColumn -> System.String Storage.Length 60
```

`DateTime2Column datetime2` and `DateTimeOffsetColumn datetimeoffset` are absent, and `Reconcile` returned an empty error list, so nothing reported a problem. The earlier measurement by `device-sqlserver-version-matrix` found the same on SQL Server 2019 LocalDB, 2019 in a Linux container and 2022 in a container: every version in the supported-version matrix has all of these types, so this is reachable everywhere.

`datetime2` and `datetimeoffset` are the two types that make it visible - both have existed since SQL Server 2008, and `datetime2` is what Microsoft's own guidance has recommended in place of `datetime` for years - but they are instances rather than the defect. The defect is the silence, and it covers every type the devices' case lists do not name: a user-defined type, `hierarchyid`, `geography`, `sql_variant`, `xml`, and on the PostgreSQL device several of its own ordinary types.

## What this ticket changes, and what it deliberately does not

**It makes the exclusion visible. It does not add type mappings.** After this ticket a `datetime2` column still does not reconcile; what changes is that the server log names it and the reconciled table variable carries a tag listing it, so a deployment can act on it instead of discovering it from missing data months later. The mapping work is a separate, larger piece and is filed as `feat-mssql-datetime2-column-mapping` in `backlog/`.

That is a decision, so here is the reasoning in full, for the reviewer and for whoever revisits it.

**Why not map `datetime2` onto D4's `DateTime`.** It would be one line in each of the two case lists, and it would be a silent wrong result rather than a silent missing column. The device registers exactly one type map per D4 type - `create type System.DateTime class "MSSQLDevice.MSSQLDateTime"` in `libraries/MSSQLDevice/Source/SystemCatalog.d4` - so a `datetime2` column mapped to `System.DateTime` is read through `MSSQLDateTime`, and `MSSQLDateTime.ToScalar` **truncates every value to whole seconds** (`new DateTime(ticks - (ticks % TimeSpan.TicksPerSecond))`, `MSSQLTypes.cs`) because that is what `datetime`'s 3.33 ms resolution needs. Its `FromScalar` also floors at 1753-01-01 and raises `ValueOutOfRange` below it, which is `datetime`'s range and not `datetime2`'s. And every `DateTime` operator the device registers is translated to T-SQL written against `datetime` (`cast({0} as datetime)`, `convert(Datetime, ...)`), so a value that survived the read would lose the same precision the moment an operator touched it. Mapping the column while leaving all of that alone is a half-fix that reads like a whole one: the application gets a column whose sub-second part is thrown away without a word. Doing it properly means a device-level D4 type of its own - the shape `SQLDevice.MSSQLBinary` already uses, which is exactly what the 2008 note in `MSSQLTypes.cs` asks for ("we need an MSSQLDateTime2 mapping to support it") - with its own type map, its own operator maps and its own migration note. That is the backlog ticket.

**Why `datetimeoffset` cannot be mapped at all.** D4 has no time-zone-aware type. There is nothing to map it to without choosing a convention and hiding it inside a device, and giving D4 such a type is a language change this release does not make.

**Why the device must not refuse the column by raising an error.** `Device.GetDeviceCatalog` is called *outside* the per-object `try`/`catch` that builds `Reconcile`'s error list (`src/engine/DAE/Schema/Device.cs`, `Reconcile(ServerProcess)` at about line 981), so an exception from `GetDeviceTables` fails the whole reconciliation rather than one table. Worse, `CheckReconcile` - the automatic path, which runs when a table variable on the device is first touched - rethrows the first error. So a deployment that today adopts a schema containing one `xml` or `geography` column anywhere, and works with that column absent, would stop working at the first use of any table variable on that device. That is a compatibility break with no upside: the data was already not reachable, and failing now removes access to the columns that do work.

**Why not a row in `Reconcile`'s own result.** It is the natural user-facing channel and it is not usable for a warning, for the same reason: `CheckReconcile` does `throw errors[0]`, so anything added to that list becomes a hard failure in automatic mode. Routing warnings there separately would mean a second list threaded through `Device.GetDeviceCatalog`, whose signature is public and virtual and is overridden by custom C# device extensions. Not worth it for this.

## The change

One site, in `SQLDevice.GetDeviceTables`: give the `if (ShouldIncludeColumn(plan, tableName, columnName, nativeDomainName))` an else branch that records the column twice over.

**In the server log, one entry per excluded column, at warning level.** `plan.ServerProcess.ServerSession.Server.LogMessage(LogEntryType.Warning, ...)` is reachable from the device library and is the channel a deployment actually reads: `Server.LogMessage` writes to the instance's log file, and to the Windows event log where the process has the rights for it. The message wants the schema, the table, the column and the native type, and wording that does not over-claim: `ShouldIncludeColumn` is an extension point a custom device may override for reasons of its own, so say the device excluded the column and name the type, rather than asserting that the type is unsupported. One line per column rather than one per table, because the column name is the actionable part; a reconciliation is a rare act, so the volume is acceptable even on a wide schema.

**On the reconciled table variable, a tag naming them.** Add `Storage.ExcludedColumns` to `localTableVar.MetaData`, carrying one entry per excluded column as the native column name and its native domain name, entries separated by a comma and a space - for the measured table above, `DateTime2Column datetime2, DateTimeOffsetColumn datetimeoffset`. The table variable is persisted into the server catalog by the reconciliation, so the tag persists with it and anything that can read a table variable's metadata can report it. Add it the way the two tags beside it at that site are added - inherited false, static true, as `Storage.Name` and `Storage.Schema` are - because it describes this physical table and must not be inherited by a table variable derived from it.

Three details that matter:

- **Add the tag only when something was excluded.** A schema with no excluded column must reconcile to exactly the table variable it reconciles to today; nothing should change for a deployment that is not affected.
- **Accumulate per table, not per device.** The loop in `GetDeviceTables` walks one row per column, ordered by table, and resets `columns` at each table boundary; the excluded list has the same lifetime. Writing the tag incrementally onto `localTableVar` as each exclusion is met is the simplest form and needs no change to `ConfigureTableVar` - `localTableVar` is in scope and is the table the row belongs to.
- **The device must not be asked for a type it rejected.** `FindScalarType` is only called inside the `if` today; keep it that way. The native domain name from the query is all the else branch needs.

Leave a `NOTE:` at the site saying that the tag's value grows with the number of excluded columns in one table, that the per-column detail is in the log either way, and that if a deployment ever meets a table wide enough for the value to be unwieldy the answer is to cap the tag and leave the log as the full record. That is a tripwire, not work for this ticket.

## The test

`tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs` is the reproduction and already knows it is one. Two changes:

- **`ReconcilesAPreExistingSchema` asserts the report.** The fixture already reads the reconciled table variable straight out of the in-process catalog, so this is `D4.MetaData.GetTag(tableVar.MetaData, "Storage.ExcludedColumns", ...)` and a comparison against the columns the fixture expects to be excluded. Derive the expectation from `ExpectedColumns` - the entries whose D4 type is null are exactly the excluded set - rather than writing the string a second time, so a later change to the table drives both halves.
- **`ExpectedColumns`' remarks change, its entries do not.** `DateTime2Column` and `DateTimeOffsetColumn` stay null: they are still dropped. Rewrite the paragraph that calls that a defect this ticket owns, to say instead that the two types are not mapped, that the exclusion is now reported, and that `feat-mssql-datetime2-column-mapping` is where a mapping would come from. The failure message on the "now reconciles" branch is still right as it stands.

Be honest in the handoff about what that covers: the fixture is ignored unless `DATAPHOR_TEST_MSSQL` names a server, and CI supplies LocalDB, so the assertion is real in CI but there is **no offline test of the reporting**, because `GetDeviceTables` needs a cursor over the device's own catalog query and the SQL recorder's canned cursor answers one integer column by design. Making that path testable with no server is filed as `debt-offline-device-reconciliation-tests` in `backlog/`; do not attempt it here.

Run it the way this ticket's research did: `sqllocaldb start MSSQLLocalDB`, then `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLVersionMatrixTest"`. Add `FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests` because the changed file is the shared device base class both golden fixtures drive, and `FullyQualifiedName~LiveDeviceTest` since it is the other live user of it.

## The documentation

**The user's guide already describes the defect and has to describe the new behaviour instead.** `docs/users-guide/dataphor-service.md`, in "Which SQL Server versions work" (the paragraph at about line 213), says today that `datetime2` and `datetimeoffset` columns are "left out of the reconciled table variable, with nothing said about it" and that this is a defect expected to change. Rewrite it: the two types are still not mapped, the device now names every column it left out in the server log and in the table variable's `Storage.ExcludedColumns` tag, and a schema that needs these columns in Dataphor can expose them through a SQL Server view that casts them to `datetime`. Say plainly that the same reporting covers any type the device does not map, not only these two. Leave the sentence about the `nvarchar` length defect alone - `bug-mssql-device-text-columns-lose-characters` owns it - but check that the surrounding "both of these are defects rather than decisions" sentence still reads correctly once one of the two has changed character.

**A migration-notes entry, in the same commit.** `docs/migration-notes/devices-and-connections.md` (2,273 words of its 4,000-word cap, so there is room) is the page. The change a deployment can notice is the new warning in the instance log and the new tag on reconciled table variables; nothing that worked stops working, and no column changes. The `Look for` cell has no literal string an application would contain - an application does not mention any of this - so use the `nothing literal - <how to tell instead>` form, where how to tell is that the deployment has a device definition whose reconciliation master is the device, pointed at a schema it did not create. Run `python tools/docs-migration-notes/check_notes.py` after adding it.

## Out of scope

- **The PostgreSQL device's case lists.** Its `ShouldIncludeColumn` and `FindScalarType` are missing the spellings of types the device creates itself, so it drops columns of its own tables. Same class, different site, its own ticket: `bug-pgsql-device-drops-its-own-column-types`, which can land before or after this one. Do not edit `PostgreSQLDevice.cs` here.
- **Mapping `datetime2`, `datetimeoffset`, or any other type.** `feat-mssql-datetime2-column-mapping` in `backlog/`.
- **The `nvarchar` length defect** the same fixture records: `bug-mssql-device-text-columns-lose-characters`.
- **Uncommenting the `datetime2` and `datetimeoffset` cases in `MSSQLDevice.ShouldIncludeColumn` and `FindScalarType`.** Leave them out. Replace the bare `//case` lines with a comment that says why they are not mapped and names the backlog ticket, so the next reader does not uncomment them and call it a fix. The 2008 TODO blocks at the top of `MSSQLTypes.cs` should name the ticket too, and otherwise stay as they are.

## TODO

- Add the else branch to `SQLDevice.GetDeviceTables` in `libraries/SQLDevice/Source/SQLDevice.cs`: the warning log entry per excluded column, and `Storage.ExcludedColumns` accumulated onto the reconciled table variable, added only when non-empty. Include the `NOTE:` about the tag's growth.
- Replace the commented-out `datetime2` and `datetimeoffset` cases in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs` with a comment that says why they are not mapped and names `feat-mssql-datetime2-column-mapping`; name the ticket in the `TODO: Support for datetime2` and `datetimeoffset` blocks in `MSSQLTypes.cs`.
- Extend `ReconcilesAPreExistingSchema` in `tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs` to assert the tag, deriving the expected set from `ExpectedColumns`; rewrite the `ExpectedColumns` remarks so they describe a documented limitation rather than a defect in waiting.
- Rewrite the reconciliation paragraph in `docs/users-guide/dataphor-service.md` under "Which SQL Server versions work".
- Add the migration-notes entry to `docs/migration-notes/devices-and-connections.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Preserve each file's tabs, line endings and byte-order-mark state. `SQLDevice.cs` and `MSSQLDevice.cs` are not formatted alike; `MSSQLTypes.cs` and `MSSQLVersionMatrixTest.cs` have a byte-order mark. Check each rather than assuming.
- `dotnet build Dataphor.slnx`, then the targeted tests named above. Name the filters you ran in the handoff, and say which of them actually had a server.
