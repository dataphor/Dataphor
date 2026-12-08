description: When Dataphor read the shape of a PostgreSQL database it left out columns of several ordinary types, including three it creates itself, so a table Dataphor had created in PostgreSQL came back with fewer columns than it wrote. It now knows the names PostgreSQL actually reports, and a new test keeps the two halves of that list from drifting apart again.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What was wrong, in one paragraph

A device whose reconciliation master is the device reads the tables already in its database and builds a D4 table variable per table. For every column it asks itself two questions, each answered by a switch on the column's SQL type name: `ShouldIncludeColumn`, whether to take the column at all, and `FindScalarType`, which D4 type it becomes. Both switches in `PostgreSQLDevice.cs` had been written by copying the SQL Server device's lists, so most of what they tested for were T-SQL spellings, and the PostgreSQL names for several ordinary types were in neither list - `bytea`, `uuid`, `character`, `double precision` and the two `with time zone` types. Three of the missing names are types the device creates itself, so a device pointed at a table it had created lost columns it had written. Behind the same door sat a second defect: the `binary` and `timestamp` arms of `FindScalarType` resolved `SQLDevice.PostgreSQLBinary`, a D4 type that no library in the tree has ever declared, so those arms raised an identifier error rather than mapping anything. They were unreachable only because `binary` is a T-SQL spelling - the same copy-paste that dropped the columns is what kept the broken arm dormant.

## What changed

**`libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs`** - both switches, and nothing else in the file:

- `bytea` is taken and mapped to `System.Binary` with no `Storage.Length` tag (PostgreSQL rejects `bytea(n)`, and the reconciliation query already reports a `bytea` column as deferred-access, which is the shape a `System.Binary` column has).
- `uuid` is taken and mapped to `System.Guid`, beside the `uniqueidentifier` arm already there for the T-SQL spelling.
- `character` is taken and mapped to `System.String` with the length tag, on the arm that already carries `char`, `varchar` and `character varying`.
- `double precision` is taken and mapped to `System.Decimal`, on the arm that already carries `float` and `real`, with a `NOTE:` at the site about a value whose magnitude or precision a D4 `Decimal` cannot hold - pre-existing behaviour of the `float` and `real` arms in both SQL devices rather than something this change introduces.
- The `binary` case is gone from both switches, and so is the `public const string PostgreSQLBinaryScalarType`. A column a server reports as `binary` is now excluded and reported, which is strictly better than an identifier error.
- `timestamp` stays in `ShouldIncludeColumn` and its mapping moved to the `System.DateTime` arm, beside `timestamp without time zone`. PostgreSQL reports the long form, so this arm is belt and braces; it is also the right answer if anything ever reports the short one.
- Comments at the three deliberate gaps (`time without time zone`, `time with time zone`, `timestamp with time zone`) naming `bug-pgsql-device-time-is-timestamp` and `feat-mssql-datetime2-column-mapping`, and a comment saying why the dead T-SQL spellings are kept rather than cleaned out.

**`tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs`** - one new fixture, no database server, both SQL devices. For each device a table of cases - a SQL type name, and either the D4 type the device must map it to (with or without a `Storage.Length` tag) or `excluded` - and each case asserts **both** switches: `ShouldIncludeColumn` agrees with the table, and the mapping either returns exactly that D4 type and tag or, for an excluded name, refuses with error 126103. Both methods are called by reflection, because a device library's assembly is loaded from the runtime layout at run time and this project cannot reference either device type; the pattern is `MSSQLVersionMatrixTest`'s. The devices are created from the translation goldens' own definitions (recording connection class, all three connect-on-start settings off) and never started - neither method connects.

**`docs/migration-notes/devices-and-connections.md`** - one entry, with its `tools/docs-migration-notes/pages.tsv` line. It carries both halves of what a deployment can notice: a table variable adopted from an existing PostgreSQL schema gains columns (a derived form gains a field per column, a `select` returns more columns), and the removed public constant, which a custom C# extension naming it would see.

## How to validate

Build, then the targeted set:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
```

What that gave here: build clean (0 errors, 204 warnings, all pre-existing); **75 passed, 0 failed, 11 s** - 65 of them the new fixture (30 SQL Server cases, 35 PostgreSQL ones, 6.3 s on its own) and 10 the two golden fixtures, which both pass unchanged. **No golden file moved**, which is the point: this ticket changes only what the device makes of a schema it reads, never what it emits. `check_notes.py` reports 281 entries on 23 pages, 0 errors; `check_size.py` 47 files, 0 over the limit. `LivePGSQLDeviceTest` was also run and skips all three cases with its reason, there being no `DATAPHOR_TEST_PGSQL` here.

**The fixture was checked against the unfixed device.** With `PostgreSQLDevice.cs` at its pre-change state (restored immediately afterwards, and the file's diff re-verified), 6 of the 35 PostgreSQL cases fail and the other 29 pass: the four missing names fail because the device leaves such a column out, `binary` fails because the device takes a column it cannot map, and `timestamp` fails with the identifier error from the missing D4 type. So the fixture is the reproduction of both defects, not just a record of the fix. That is why this ticket's `repro:` is now `verified` where the implement ticket's was `static`.

If a PostgreSQL server is to hand, add `--filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~PGSQLStore"` with `DATAPHOR_TEST_PGSQL` set (AGENTS.md has the container line). Nothing in this change should move anything there, and that pass does not reconcile an existing schema.

## What the new fixture proves, and what it does not

It proves that each device's two switches agree about every name either of them lists, and what each name maps to. It says **nothing about whether a PostgreSQL server reports those names** - the spellings are PostgreSQL's documented `information_schema` values, and nothing in this repository has ever reconciled a real PostgreSQL table. The fixture's own remarks say so. The end-to-end confirmation is the obvious one - create the `AllTypes` table through a PostgreSQL device, reconcile it back, count the columns - and it belongs in `LivePGSQLDeviceTest`, where it is deliberately **not** written: no server is reachable from this run (Docker is not running on this machine), and unverified live-test code is worse than none. A reviewer who has a server may want to add it; a reviewer who does not should leave it.

It also says nothing about what a reconciled table variable ends up looking like. `SQLDevice.GetDeviceTables` builds that from these two answers and much else, and reaching it with no server needs a canned multi-column catalog result the recording connection cannot produce yet - which is `debt-offline-device-reconciliation-tests` in `backlog/`, an existing ticket that cites this one as evidence. The new fixture is the cheap half of that guarantee and does not overlap it.

## Things to look at

- **The excluded half of each case is an assertion a reviewer might not expect.** For a name the table marks `excluded`, the fixture also asserts that `FindScalarType` refuses it with error 126103. That is deliberate: it is the only way the fixture can catch the *other* direction of drift, a name that is mapped but filtered out. It does pin the deliberate symmetry both devices' comments already state, so a future release that maps one of these types has to change the table entry - which is the intent.
- **`timestamp` on the PostgreSQL device now maps to `System.DateTime`.** That arm cannot be reached by anything PostgreSQL reports, so this is a judgement about what the right answer would be rather than a measured fix. The alternative was to delete it with `binary`.
- **The dead T-SQL spellings were kept**, as the ticket asked, and the fixture records them as mapped. Removing them is cleanup with a small risk of removing one a PostgreSQL-compatible server does report.
- **The users' guide was not touched.** The ticket said to add nothing there unless the PostgreSQL section already discussed reconciling an existing schema; it does not (the SQL Server section does, under *What the device makes of a schema it did not create*), so the migration note carries this. If review disagrees, the place is `docs/users-guide/dataphor-service.md#which-postgresql-versions-work`.
- **Two device libraries in one test server.** The new fixture registers `MSSQLDevice` and `PGSQLDevice` on one engine. `LivePGSQLDeviceTest` already does that, so it is not new ground, but it is worth a glance.
- **`docs/migration-notes/devices-and-connections.md` is now 3,377 words of its 4,000-word cap** (measured after this entry; the implement ticket quoted 2,273, which was two entries ago). The next ticket that appends to this page will likely have to cut a child page first, as `tools/docs-migration-notes/README.md` describes. Nothing to do now.
- **The create device statements are copied** from the two translation golden fixtures rather than shared with them. Sharing would have meant pulling the definitions out of a class hierarchy whose set-up runs the whole translation corpus, which this fixture has no use for. The comment at the site says so.

## Out of scope, unchanged

- The silent-drop report itself: `bug-mssql-device-drops-datetime2-columns` landed before this and is what makes an excluded column appear in the log and in the table variable's `Storage.ExcludedColumns` tag.
- D4 `Time` on this device (`bug-pgsql-device-time-is-timestamp`), D4 `Money` on it (`bug-pgsql-device-money-loses-precision`), per-table reconciliation and identifier case (`bug-pgsql-device-identifier-case`) - its three lower-casing filters in the same file were left alone.
- A device-level D4 type for the time-zone-aware types (`feat-mssql-datetime2-column-mapping`).
- Collapsing the two switches into one table so they cannot disagree: both methods are public and virtual on `SQLDevice` and a custom C# device overrides them, so their shape is a compatibility surface. The new fixture catches the drift instead.
