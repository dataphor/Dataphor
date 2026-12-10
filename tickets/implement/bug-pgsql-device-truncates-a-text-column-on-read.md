description: Reading a long text column from a PostgreSQL database through Dataphor cuts the value off at eight thousand characters, with no error. A note or document longer than that comes back missing its end.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/PGSQL/, tests/goldens/devices/MSSQL/, docs/migration-notes/devices-and-connections.md, docs/modernization-plan/known-defects.md
repro: verified
difficulty: easy
----
## What is wrong, measured

The PostgreSQL device declares a D4 `SQLDevice.SQLText` column as PostgreSQL's `text`, which has no length limit (`PostgreSQLText.InternalNativeDomainName` in [libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs](../../libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs)). But the device's own catalog script maps the operator that reads such a value as a string to a cast with a width, at line 664 of [libraries/PGSQLDevice/Source/SystemCatalog.d4](../../libraries/PGSQLDevice/Source/SystemCatalog.d4):

```
create operator SQLDevice.SQLText.ReadValue(SQLDevice.SQLText) static tags {{ Storage.TranslationString = "cast({{0}} as varchar(8000))", DAE.IsSystem = "true" }},
```

PostgreSQL truncates rather than raising on an explicit cast to a length-bounded character type, so the tail of a longer value is dropped with nothing said about it.

Measured on 2026-12-09 against PostgreSQL 16.2, the whole way through the device (the route is under "How it was measured" below):

| What | Result |
|---|---|
| `text` column holding `repeat('x', 9000)`, read in SQL | 9,000 characters |
| `select char_length(cast(note as varchar(8000)))` in `psql` | **8,000**, no error, no notice |
| SQL the device emits for a read of the value as a string, at HEAD | `cast("T1"."note" as varchar(8000)) as "S"` |
| The same value read through the device into the engine, at HEAD | **8,000 characters** |
| The same, with the map changed to `class "SQLDevice.SQLScalarReadAccessor"` | 9,000 characters; emitted SQL `"T1"."note" as "S"` |
| The same, with the map changed to `cast({0} as text)` | 9,000 characters; emitted SQL `cast("T1"."note" as text) as "S"` |

So both candidate fixes work and the defect is real end to end, not only in the emitted text.

**When it bites.** The map is used wherever the representation accessor appears in an expression the device translates - reading the column as a `String` (an `add { (Note).ReadValue() ... }`, which is how an application gets a `String` out of an `SQLText` column), and the same accessor inside a restriction or a join, where the comparison is then made against the truncated value rather than the stored one. Only the first shape was measured; the rest follow from its being one operator map. A plain `select` of the column is *not* affected: the device emits the column bare there, and the engine reads the value as a deferred stream, so an application that only moves the value around sees all of it. That is why this has gone unnoticed.

A PostgreSQL `text` column reaches D4 as `SQLDevice.SQLText` through reconciliation (`PostgreSQLDevice.InternalDomainNameToScalarType`, the `text`/`ntext` arm), and a D4 `create table` can declare one by name - `SQLDevice.SQLText` is a real catalog type in the `SQLDevice` library, not a device-only type. Both routes were exercised; both emit the same cast.

## The fix

Change that one line to the read accessor the device already uses for `System.String.ReadValue` fifty lines above it:

```
create operator SQLDevice.SQLText.ReadValue(SQLDevice.SQLText) class "SQLDevice.SQLScalarReadAccessor" static tags {{ DAE.IsSystem = "true" }},
```

`SQLScalarReadAccessor` emits the operand verbatim ([libraries/SQLDevice/Source/SQLOperators.cs:1127](../../libraries/SQLDevice/Source/SQLOperators.cs)), so the read becomes the bare column - which is what the column already is. Nothing is lost and nothing redundant is sent.

`cast({0} as text)` is the other candidate and measures identically; it was weighed and is not preferred, because it emits a no-op cast on every pushed-down read and makes the device inconsistent with its own `System.String` map for no gain. Record the choice in a comment at the site, with the reason the SQL Server device next door keeps a cast and this one does not: `bug-mssql-device-text-columns-lose-characters` put `cast({0} as nvarchar(max))` on the equivalent line of [libraries/MSSQLDevice/Source/SystemCatalog.d4](../../libraries/MSSQLDevice/Source/SystemCatalog.d4) because T-SQL `ntext` cannot be compared or used in most expression positions at all, where PostgreSQL `text` can be compared, ordered and indexed like any other character type. The two lines are meant to differ.

`varchar(8000)` is T-SQL's largest single-byte width and means nothing in PostgreSQL; the line is the SQL Server device's, copied. Nothing else in the PostgreSQL catalog script mentions `8000`.

**A device's operator maps are catalog data.** They are written once, when the device is first registered, and kept under the device's `DAE.Registered` tag, so an existing catalog keeps the old map: the fix arrives with a catalog rebuild from the application's scripts, or with dropping and re-creating the device. That is the same caveat K47's migration note records for the SQL Server arm, and it belongs in the note for this one.

## What this needs beside the one-line change

### The reproduction, at the lowest layer that shows it

The read path has no test at all, which is why the line rotted. Two layers, both of which the fix owes:

- **The translation golden corpus** ([tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs](../../tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs)), which needs no database server and covers both devices from one shared corpus. Add a statement case that creates a table with an `SQLDevice.SQLText` column (`Note : SQLDevice.SQLText`, which compiles on both devices - verified) and a query case that reads it as a string (`<that table> add { (Note).ReadValue() S }`). That is four new golden files, two per device, and it is the arm that stops either device's read translation changing unnoticed again. The corpus's own remark says only system scalar types appear in it so that it compiles everywhere; `SQLDevice.SQLText` satisfies that - it comes from the `SQLDevice` library, which every case's libraries already include - so extend the remark rather than contradicting it.
  - **Expect the SQL Server create-table golden to print `ntext`**, which is what `MSSQLDevice.MSSQLText` declares. That is current behaviour and is not this ticket's to change: `ntext` is a compatibility surface and is deprecated by Microsoft rather than removed. Leave a `NOTE:` at the new corpus case saying so, so the next reader does not take the golden for a fresh defect.
- **One live case** in [tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs](../../tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs): create a `text` column on the server holding more than 8,000 characters, reconcile that one table, read the value back as a `String` and assert its length. A golden pins the SQL; only this pins that the characters survive. Follow the fixture's existing shape - `CreateTheBooleanTable` / `ReconcileOneTable` / `DropTheTable` - which creates the schema through `SQLDevice.SQLExecute` and reconciles by native name because the fixture shares one database with the device-coverage corpus.

### Documentation

- **Migration note**, in [docs/migration-notes/devices-and-connections.md](../../docs/migration-notes/devices-and-connections.md) - the page the SQL Server arm's entry is on. The change is one an application can notice: a value that used to come back short now comes back whole, and a restriction over such a value starts matching what is stored. `Look for` should name the literal strings an application or a device script would contain - `SQLText`, `varchar(8000)`, `text`, `PostgreSQLDevice.PostgreSQLText` - and the remedy column has to carry the catalog-data caveat above. Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- **A known-defects row** in [docs/modernization-plan/known-defects.md](../../docs/modernization-plan/known-defects.md), next free id `K51` (the file runs to `K50`), carrying the measurements in the table above. Run `python tools/docs-size-check/check_size.py` if an architecture page under `docs/architecture/` is touched as well.

### How it was measured, so the next stage re-measures instead of re-deriving

A PostgreSQL server is reachable on this machine without Docker: `initdb` a trust-auth cluster from the installed PostgreSQL 16 binaries at `C:\Program Files\PostgreSQL\16\bin` on a spare port, which takes about ten seconds. Then either run the gated fixtures with `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=<port>;Username=postgres;Password='`, or drive the device by hand with `artifacts/layout/debug/bin/dataphor.exe d4 run <file> --in-process` over a copied `artifacts/layout/debug/Libraries` folder. For the by-hand route, in this order: `System.RegisterLibrary('PGSQLDevice')` as a batch of its own, then `SetLibrary('PGSQLDevice')`, then `create device <name> reconciliation { mode = { command }, master = device } class "PostgreSQLDevice.PostgreSQLDevice"` with `"Server"`, `"Port"`, `"Database"` and the three `Should*` settings `"True"`, then `CreateDeviceUser('Admin', '<device>', 'postgres', '')`. Three traps cost time here: without `master = device` the reconciliation tries to create the table instead of adopting it and reports *Unknown identifier*; a `Reconcile(...)` whose script ends in `raise` is rolled back with the rest of the block, so reconcile in one script and query the catalog in the next; and `SQLDevice.D4ToSQL('<device>', '<expression>')` returns the emitted statement without executing anything, which is how the before and after SQL above was read.

To measure the code change itself without rebuilding the solution, `git worktree add --detach <scratchpad>/head HEAD`, patch `SystemCatalog.d4` there, `dotnet build libraries/PGSQLDevice/Source/DAEDevicePGSQL.csproj` (about 30 s cold, 7 s warm) and copy the one `AlphoraPGSQLDevice.dll` it produces over the copy in a *second* copied `Libraries` folder with its own instance directory. `SystemCatalog.d4` is an embedded resource of that assembly, so the map change travels with it. Stop the cluster and `git worktree prune` afterwards.

## Not part of this

- Several other `bug-pgsql-device-*` tickets in `fix/` are per-type representation defects in the same catalog script. This is not an arm of any of them: those are about what the device *declares*, this is about what it *reads*.
- `tickets/plan/debt-sql-translation-coverage.md` also names the golden fixture, but its site is the SQL emitter's own unit coverage (`src/engine/DAE/Language.SQL/`), not the corpus. No overlap.

## TODO

- Replace the `SQLDevice.SQLText.ReadValue` map at [libraries/PGSQLDevice/Source/SystemCatalog.d4](../../libraries/PGSQLDevice/Source/SystemCatalog.d4) line 664 with `class "SQLDevice.SQLScalarReadAccessor"`, preserving the file's tabs, CRLF state and byte-order-mark state, and comment the site with why this device needs no cast where the SQL Server device does.
- Add the two shared corpus cases to `DeviceTranslationGoldenTests` (a create-table statement case with an `SQLDevice.SQLText` column, and a query case reading it through `(Note).ReadValue()`), generate the four goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1`, and read every line of each new file before checking it in - including the SQL Server create, which will say `ntext`.
- Add the `NOTE:` at that corpus case recording that `ntext` is what the SQL Server device declares today and is deliberate.
- Add the live PostgreSQL case to `LivePGSQLDeviceTest` that writes more than 8,000 characters into a `text` column, reconciles it and asserts the length read back.
- Add the migration-note entry and run `python tools/docs-migration-notes/check_notes.py`.
- Add known-defect row `K51` with the measurements.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: the two golden fixtures by name (`PGSQLDeviceTranslationGoldenTests`, `MSSQLDeviceTranslationGoldenTests`) and `LivePGSQLDeviceTest` with `DATAPHOR_TEST_PGSQL` pointed at a local cluster, with `--filter` naming them. Name the filters and the live result in the handoff.
