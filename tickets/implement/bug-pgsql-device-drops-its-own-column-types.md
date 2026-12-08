description: When Dataphor reads the shape of a PostgreSQL database, it leaves out columns of several ordinary types - including three it creates itself - so a table Dataphor created in PostgreSQL comes back with fewer columns than it wrote. Teach it the names PostgreSQL actually reports, and add a test that keeps the two halves of that list from drifting apart again.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/PGSQLDeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/Table.AllTypes.sql, docs/migration-notes/devices-and-connections.md
repro: static
difficulty: medium
----
## What is wrong

A device whose reconciliation master is the device reads the tables already in its database and makes a D4 table variable for each. For every column it asks the device two questions, both answered by a switch on the column's SQL type name: `ShouldIncludeColumn`, whether to take the column at all, and `FindScalarType`, which D4 type it becomes. A column the first rejects is left out of the table variable (`bug-mssql-device-drops-datetime2-columns` is the ticket that makes that visible rather than silent).

Both switches in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs` were written by copying the SQL Server device's lists and adding a few PostgreSQL spellings, so most of what they test for are T-SQL type names - `uniqueidentifier`, `image`, `nvarchar`, `smalldatetime`, `varbinary`. What the device actually asks PostgreSQL for is `information_schema.columns.data_type` (`GetDeviceTablesExpression` in the same file), and PostgreSQL's names for several ordinary types are in neither list.

**Three of the missing names are types the device creates itself**, which is what makes this more than an incomplete list. The repository's own checked-in golden for what this device emits, `tests/goldens/devices/PGSQL/Table.AllTypes.sql`, has the device writing:

```
"Clock" time not null,
"Identifier" uuid not null,
"Payload" bytea not null,
```

and none of the three names PostgreSQL reports for those columns appears in `ShouldIncludeColumn`. So a device pointed at a table it created itself reconciles back fewer columns than it wrote - three of that table's ten.

| What `information_schema` reports | In the lists? | What it is |
|---|---|---|
| `bytea` | no | what the device creates for a D4 `Binary` column |
| `uuid` | no | what it creates for a D4 `Guid` column |
| `time without time zone` | no | what it creates for a D4 `Time` column |
| `character` | no - the list has T-SQL's `char` | a fixed-length text column |
| `double precision` | no | a 64-bit float column |
| `timestamp with time zone`, `time with time zone` | no | the time-zone-aware pair |

`repro: static`. The case lists and the generated column types are read off the code and the checked-in goldens; the `data_type` spellings in the table above come from PostgreSQL's documented behaviour, because **nothing in this repository has reconciled a real PostgreSQL table**. The PostgreSQL device's whole test coverage is the translation goldens, which never read a schema back. What would confirm it end to end is the obvious thing - create that `AllTypes` table through a PostgreSQL device, reconcile it back and count the columns - and `device-pgsql-port`'s live fixture (`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`) is where such a case belongs if a server is ever to hand. The fixture this ticket adds does not need one, and does not need the spellings to be right either: see below.

## A second defect behind the same door

`FindScalarType`'s `binary` and `timestamp` arms resolve the D4 type named by the constant `PostgreSQLBinaryScalarType`, which is `"SQLDevice.PostgreSQLBinary"` - and **there is no such D4 type anywhere in the tree.** `libraries/SQLDevice/Documents/Register.d4` declares `SQLText` and `MSSQLBinary` and nothing named `PostgreSQLBinary`; the only `PostgreSQLBinary` in the tree is the C# class the device registers as its type *map* for `System.Binary` (`libraries/PGSQLDevice/Source/SystemCatalog.d4` line 160). So `Compiler.ResolveCatalogIdentifier(plan, "SQLDevice.PostgreSQLBinary", true)` fails to resolve rather than returning a type, and those two arms raise an identifier error instead of mapping a column.

They are unreachable today only because `binary` and `timestamp` are T-SQL spellings - the same copy-paste that drops the columns above is what keeps this dormant. It is a latent defect rather than a tripwire: the moment anything reports `binary` for a column, that arm is wrong. Fix it in this ticket, because it is at the same site and because the obvious correction to the `bytea` gap is to point something at that constant.

## The mapping to use, and why each one

Add to both switches, in the PostgreSQL spelling, mapping each to the D4 type the device already uses for it:

- **`bytea` to `System.Binary`**, with no `Storage.Length` tag: `bytea` carries no declared length, and the device's reconciliation query already flags `bytea` and `text` as deferred-access columns, which is the shape a `System.Binary` column has. This is what the device creates for a D4 `Binary`, so a round trip through the device is then consistent. It also makes `PostgreSQLBinaryScalarType` plainly dead.
- **`uuid` to `System.Guid`**, matching the `uniqueidentifier` arm that is already there for the T-SQL spelling and what the device creates for a D4 `Guid`.
- **`character` to `System.String`** with the `Storage.Length` tag, on the arm that already handles `char`, `varchar` and `character varying`.
- **`double precision` to `System.Decimal`**, on the arm that already handles `float` and `real`. Leave a `NOTE:` there rather than widening the question: a `double precision` value outside D4 `Decimal`'s range or precision will not survive the read, and that is true of the existing `float` and `real` arms in both SQL devices already, so it is pre-existing behaviour and not this ticket's business. State the condition in the note - if a deployment ever stores magnitudes a decimal cannot hold, the read is where it fails.
- **Delete the dead `binary` arm** from `FindScalarType` and from `ShouldIncludeColumn`, and delete the `PostgreSQLBinaryScalarType` constant. A column PostgreSQL ever reports as `binary` is then excluded and reported, which is strictly better than an identifier error.
- **Keep `timestamp` in `ShouldIncludeColumn`, and move its `FindScalarType` arm to `System.DateTime`**, beside `timestamp without time zone`. PostgreSQL's `information_schema` reports the long form, so this is belt and braces rather than a measured need - but it is the right answer if anything ever reports the short one, and it is what the device creates for a D4 `DateTime`.

Three deliberately left out:

- **`time without time zone`.** `bug-pgsql-device-time-is-timestamp` owns the D4 `Time` question on this device and has to settle it first: the device declares a `Time` column `time` while every operator it registers over that column is written for `timestamp`, so a `Time` value can be written but not compared. Mapping `time without time zone` to `System.Time` before that is settled would reconcile a column into a table variable that cannot be restricted or joined on. `FindScalarType`'s commented-out `time` case with its `// TODO: Support time type` is at the same arm, which is where that ticket will be working. Say so in a comment at the site naming the ticket, so the gap reads as owned rather than overlooked.
- **`timestamp with time zone` and `time with time zone`.** D4 has no time-zone-aware type, so there is nothing to map them to without choosing a convention and hiding it in a device. The same gap on SQL Server is `datetimeoffset`; `bug-mssql-device-drops-datetime2-columns` states it and `feat-mssql-datetime2-column-mapping` is where the question is parked. Comment at the site and name that reasoning.
- **The rest of the T-SQL spellings.** `nvarchar`, `nchar`, `ntext`, `image`, `varbinary`, `smalldatetime`, `smallmoney`, `uniqueidentifier` and `datetime` are dead on this device but harmless: each has a matching `FindScalarType` arm, so nothing can fail through them, and removing them is cleanup with a small risk of removing one that a PostgreSQL-compatible server does report. Leave them, and let the fixture below record them as what they are.

## The test

**One new fixture, running with no database server, pinning both switches for both SQL devices.** This is the test that would have caught the bogus `SQLDevice.PostgreSQLBinary` resolution and that keeps the two lists from drifting apart again, and it belongs in this ticket rather than in a later one because the drift is the defect.

The shape: for each device, a table of cases - a SQL type name as the server reports it, and either the D4 type name the device must map it to or "excluded" - asserted through both methods at once. `ShouldIncludeColumn` must agree with the table, and for every included name `FindScalarType` must return that D4 type rather than throwing. The pairing is the point: an entry included by one and unmapped by the other is the bug.

Mechanics worth knowing before starting, so none of this is rediscovered:

- **No server is needed**, because neither method connects. `PGSQLDeviceTranslationGoldenTests` already starts the PostgreSQL device with `"ConnectionClass" = "SQLRecorder.RecordingConnection"` and the device's three connecting-on-start switches turned off; `MSSQLDeviceTranslationGoldenTests` does the same for the SQL Server device. Reuse that device definition rather than inventing one - either by deriving the new fixture from `InProcessTestFixture` and copying the `create device` statement, or by lifting the definition into something both fixtures name. Do not derive from `DeviceTranslationGoldenTests`: that class runs the whole translation corpus in its setup, which has nothing to do with this.
- **Call the two methods by reflection.** A device library's assembly is loaded from the runtime layout at run time, so the test project cannot reference `SQLDevice` or either device type - the same reason `MSSQLVersionMatrixTest` reads `MajorVersion` by reflection. The parameter and return types are all engine types the test project does reference: `ShouldIncludeColumn(Plan, string, string, string)` returns `bool`, and `FindScalarType(Plan, string, int, D4.MetaData)` returns a `Schema.ScalarType` whose `Name` is what to assert.
- **The `Plan` has to be on the device's library.** `FindScalarType`'s `text` arm resolves `SQLDevice.SQLText` through `Compiler.ResolveCatalogIdentifier`, so build the plan from a process whose current library is the device's, as the golden fixtures' setup does.
- **Assert the `Storage.Length` tag too**, by passing a fresh `MetaData` and a length of the fixture's own choosing. That pins which arms carry a length and does **not** touch `bug-mssql-device-text-columns-lose-characters`: the defect that ticket owns is in the number the reconciliation query reports for a Unicode column, and `FindScalarType` is handed that number rather than computing it, so a fixture that supplies its own length records nothing about it.
- **Say in the fixture's remarks what it does not know.** It asserts the device's behaviour for a name, not that PostgreSQL reports that name. The spellings come from PostgreSQL's documentation; only a live reconciliation confirms them, and `LivePGSQLDeviceTest` is where that case goes when a server is available.

Run it with `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~<the new fixture>|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests"`, and add `FullyQualifiedName~LivePGSQLDeviceTest` and `FullyQualifiedName~LiveDeviceTest` if a PostgreSQL or SQL Server server is to hand. No golden file should move: this ticket changes only what the device makes of a schema it reads, never what it emits. If a golden does move, stop and find out why before updating it.

## The documentation

A migration-notes entry in `docs/migration-notes/devices-and-connections.md` (2,273 words of its 4,000-word cap), in the same commit. What a deployment can notice: a PostgreSQL device that reconciles an existing schema now brings in `bytea`, `uuid`, `character` and `double precision` columns that it previously left out, so a table variable adopted from such a schema gains columns - which an application can see, because a form derived from that table variable gains fields and a `select` over it returns more columns. Columns of the two `with time zone` types and of `time` are still left out, now reported rather than silent once `bug-mssql-device-drops-datetime2-columns` lands. The `Look for` cell wants the literal strings an application would contain: `PostgreSQLDevice.PostgreSQLDevice` and `bytea` and `uuid` will not appear in D4, so use the `nothing literal - <how to tell instead>` form, where how to tell is a PostgreSQL device definition whose reconciliation master is the device. Run `python tools/docs-migration-notes/check_notes.py` after adding it.

The PostgreSQL section of the user's guide (`docs/users-guide/dataphor-service.md`, "Which PostgreSQL versions work") lists what to avoid on this device today. Check whether it says anything about reconciling an existing schema; if it does not, this ticket does not need to add a section - the migration note carries it - but if it does, keep the two consistent.

## Out of scope

- **The silent drop itself.** `bug-mssql-device-drops-datetime2-columns` changes `SQLDevice.GetDeviceTables` so that an excluded column is named in the log and on the table variable. The two tickets are independent and can land in either order; neither blocks the other, and they touch different source files.
- **D4 `Time` on this device.** `bug-pgsql-device-time-is-timestamp`.
- **D4 `Money` on this device.** `bug-pgsql-device-money-loses-precision`.
- **Per-table reconciliation and identifier case.** `bug-pgsql-device-identifier-case`. It is in the same file; leave its three lower-casing filters alone.
- **Collapsing the two switches into one table** so they cannot disagree. Both methods are public and virtual on `SQLDevice` and a custom C# device overrides them, so changing their shape is a compatibility surface for extensions. The fixture above catches the drift instead, which is the cheaper half of the same guarantee.

## TODO

- Add `bytea`, `uuid`, `character` and `double precision` to both switches in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs`, with the D4 types above; move `timestamp` onto the `System.DateTime` arm.
- Delete the `binary` case from both switches and the `PostgreSQLBinaryScalarType` constant.
- Add the comments at the `time` and `with time zone` gaps naming `bug-pgsql-device-time-is-timestamp` and `feat-mssql-datetime2-column-mapping`, and the `NOTE:` on the `double precision` arm about values outside `Decimal`'s range.
- Add the new fixture under `tests/DAE.Server.Tests/`, covering both devices, by reflection, with no server; include the remarks about what it does not know.
- Add the migration-notes entry and run `python tools/docs-migration-notes/check_notes.py`.
- Preserve the file's indentation, line endings and byte-order-mark state - `PostgreSQLDevice.cs` mixes spaces and tabs line by line, so match the lines you are editing rather than the file.
- `dotnet build Dataphor.slnx`, then the targeted tests named above. Name the filters you ran in the handoff.
