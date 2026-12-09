description: A table that holds pictures or documents and was written without saying which of its columns identify a row can no longer be created in a SQL Server or PostgreSQL database - it is refused outright, where before it was created and worked. Work out the identifying columns from what the database can actually compare, so such a table is created again.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Schema/Device.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/MSSQLDeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/PGSQLDeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL, tests/goldens/devices/PGSQL, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/d4-language.md, docs/migration-notes/extensions-engine.md, docs/users-guide/dataphor-service.md, docs/architecture/devices.md
difficulty: medium
repro: verified
----
## What is wrong

A D4 table declaration may leave out the `key` clause, and the compiler then works out the key for itself: it takes every column whose type the engine can order (`Compiler.CompileTableVarKeys`, the `ensureKey` branch at `src/engine/DAE/Compiling/Compiler.cs:3256`, and the same loop in `Compiler.EnsureKey` at 3312). `bug-binary-comparison-needs-the-mssql-device` taught the engine to order `Binary` and `Graphic`, so such a column is now part of an inferred key.

A device refuses to store a table whose key holds a column *the device* cannot compare (`SQLDevice.CheckSupported`, `libraries/SQLDevice/Source/SQLDevice.cs:424`), and neither SQL device maps any comparison for `System.Binary` or `System.Graphic`. So a declaration with no `key` clause and a picture column now fails to compile with Dataphor error 113221 where before the column was left out of the inferred key and the table was created and worked.

## What was measured, and what it rules out

Measured 2026-12-09 on `modernization` at `4ba110c6`, with no database server: a throwaway fixture created each device with the recording connection of `tests/libraries/TestFramework.SQLRecorder` (the arrangement `DeviceTranslationGoldenTests` uses) and put statements through it. Both devices behave identically.

| Declaration | Today |
|---|---|
| `create table T in D { ID : Integer, Payload : Binary };` | refused, 113221, naming `Payload` |
| `create table T in D { Payload : Binary };` | refused, 113221, naming `Payload` |
| `create table T in D { ID : Integer, Doc : Graphic };` | refused, 113221, naming `Doc` |
| `create table T in D { ID : Integer, Payload : Binary, key { ID } };` | created; `Payload` held as `image` (SQL Server) or `bytea` (PostgreSQL), unique index on `ID` alone |
| `create table T in D { Payload : Binary, key { } };` | created, no index at all, and **reads back** - the generated select carries no `order by` |
| `create table T in D { ID : Integer, Payload : Binary, key { Payload } };` | refused, 113221 |

Two of those rows settle the design.

**Simply dropping the refusal does not work.** With the key-column check deleted from `CheckSupported` (an experiment, reverted), the same two declarations fail *earlier and worse*: `Device "..." does not support retrieval for the table variable "..."`, Dataphor error 104137. Every read of a device table is given an order that is a superset of the table's clustering key (`SQLDevice.DetermineCursorBehavior`, `libraries/SQLDevice/Source/SQLDevice.cs:654`), `SQLDevice.TranslateOrder` marks the plan unsupported when it cannot compare an order column (line 1645), and `BaseTableVarNode.DetermineDevice` *throws* on an unsupported plan rather than falling back (`src/engine/DAE/Runtime.Instructions/TableNodes.cs:1837`). So a table keyed on a column the device cannot compare could be created and then never read. The refusal is right in substance; what is wrong is the inference that walks into it.

**Mapping the comparisons is not available to the SQL Server device.** It declares a D4 `Binary` or `Graphic` column as `image` (`MSSQLBinary` and `MSSQLGraphic`, `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs:510` and `:527`), and SQL Server will not compare, sort or index an `image` column at all. The device's own `SQLDevice.MSSQLBinary` type does map all six comparisons and does get a unique index, because it is a fixed-width `binary(n)` - which is the measurement that shows the obstacle is the column type, not the device's willingness.

**Nothing shipped is affected.** Every table with a `Binary` or `Graphic` column in `libraries/`, `samples/` and `tests/libraries/` names its key explicitly (`samples/Sample.Shipping/Documents/Schema.CustomerTables.d4` is the one in a SQL device, and it has `key { Customer_ID }`). The three key-inference probes in `tests/libraries/TestFramework.Coverage.Scripts/Documents/BinaryComparison.d4` create their tables in the default in-memory device, so they are not affected either and must keep passing. What is affected is a customer application's own declaration.

## The change

**The key a base table variable infers is over the columns the device that holds it can compare.** That is the principle to write down and the whole of the behaviour change. It restores exactly what the engine did before `bug-binary-comparison-needs-the-mssql-device`, for device tables only: a table in the in-memory device keeps the wider key that ticket gave it, which was the repair.

Concretely:

- `Schema.Device` gains `public virtual bool SupportsComparison(Plan plan, Schema.IDataType dataType)` returning `true` - a device that stores D4 values natively compares whatever the engine compares. `SQLDevice.SupportsComparison` already has that exact signature (`libraries/SQLDevice/Source/SQLDevice.cs:1728`); make it an `override`.
- The `ensureKey` branch of `Compiler.CompileTableVarKeys` takes the columns that pass **both** `Compiler.SupportsComparison` and, where the table variable is a `Schema.BaseTableVar`, its device's. Call `plan.EnsureDeviceStarted(device)` first, as `Compiler.CouldGenerateDeviceScalarTypeMap` does (line 9119) - an unstarted device resolves nothing and would narrow the key to nothing. Skip the device entirely when `plan.InLoadingContext()`: a stored definition always carries its key explicitly, so the branch does not fire there, and asking a device during catalog load is a hazard for no gain.
- `Compiler.EnsureKey` holds the same loop. Its callers pass result and derived table variables rather than base ones, so the device arm is unreachable from them today; keep the two loops in agreement rather than letting them drift, or factor the one loop out and call it from both.
- An explicit `key` clause is untouched. `CheckSupported` still refuses it with 113221, which is now the *only* way to reach that error - and a writer who wrote `key { Payload }` named the column, so the message naming the column and its type is actionable as it stands. Leave its text alone.

Two consequences to state rather than discover. A table whose *only* columns are pictures infers `key { }` and so holds exactly one row - that is what it did before this release, and it is what device case 70 of the coverage corpus fails against; `feat-let-a-sql-device-key-a-binary-column` owns making that case pass and is what the known-failure entry below points at. And the same declaration now gets a different key in the in-memory device and in a SQL device; that is the point of the principle, and the `NOTE:` below is where a future reader meets it.

Leave a `NOTE:` at the inference site saying what the device arm is for and that a device may narrow an inferred key to nothing, naming `feat-let-a-sql-device-key-a-binary-column`, so the next reviewer does not read the narrowing as a slip.

## Tests

The reproduction is at the lowest layer that shows it, which needs no database server: the device translation goldens (`tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs`), whose corpus is shared so that neither device ends up with less of a net than its sibling.

- Two statement cases, with a golden each under `tests/goldens/devices/MSSQL/` and `tests/goldens/devices/PGSQL/`: a keyless table of an `Integer` and a `Binary` column (the create, and the unique index over the `Integer` column alone - the narrowed key's fingerprint in the SQL), and a keyless table of a `Binary` column only (the create, and no index). Both fail to compile today, which is the reproduction.
- One test asserting the inferred key itself, which the SQL cannot show: `Script(ObjectName(...))` of those two tables contains `key { .ID }` and `key {  }` respectively. The fixture's `EvaluateString` runs on the process the device's library is current on.
- The refusal of an explicit `key` clause over a `Binary` column, carrying error code 113221. `UnsupportedCase` and `TheDeviceRefusesWhatItCannotTranslate` take expressions only, so this is the first statement a device must refuse; give `UnsupportedCase` a kind (reuse `TranslationCaseKind`) and execute a statement case rather than translating it. Keep the list **shared** between the two devices - both refuse this identically - beside the per-device expression lists that are there now.

No other new test. The key-inference probes in `BinaryComparison.d4` already cover the in-memory side, and a coverage script cannot reach a SQL device.

## Records to update

- **`docs/migration-notes/d4-language.md`** carries the existing entry whose `Look for` cell names `Binary`, `Graphic`, `create table` and `MSSQLBinary`. Its middle sentence - that a table in a SQL device "is refused outright where it used to be accepted" - becomes wrong and must be replaced by what this change does: a table in a SQL device infers its key from the columns that device can compare, so such a declaration behaves as it did before this release, and only an explicit `key` clause over such a column is refused. **The page is at 3,963 of its 4,000-word cap** (measured 2026-12-09 with `python tools/docs-size-check/check_size.py`), so the replacement has to be shorter than what it replaces; the entry is one long paragraph and tightening it is the way to pay for the new sentence. Run `python tools/docs-migration-notes/check_notes.py` and the size check afterwards.
- **`docs/migration-notes/extensions-engine.md`** gains an entry for the new virtual on `Schema.Device`: a custom device class in C# may override it, and one that stores values natively need not. `Look for`: `SupportsComparison`, `Schema.Device`. That page is at 1,920 words, so there is room.
- **`docs/users-guide/dataphor-service.md`** has the bullet at line 248, under *What still fails, and what is not yet proved*, saying a table keyed on a `Binary` column is refused when it is created. Rewrite it for what the corpus case does after this change - a keyless table of one `Binary` column gets a key of no columns in a SQL device, holds one row, and so refuses the corpus's second distinct value - and point at the feat ticket.
- **`docs/architecture/devices.md`** is the page that owns the subject and is where the principle goes, in one or two sentences. **It is at 1,397 of its 1,500-word cap**, so keep the addition under about 80 words; if it will not fit, split the page per the hierarchy rule in the root `AGENTS.md` rather than raising the cap. Note that `tickets/blocked/device-pushdown-comparison-and-order-semantics.md` also proposes text for this page, so whoever lands first leaves less room.
- **`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`** records a known-failure family for case 70 naming *this ticket's* slug and the message `does not support comparison for the type "System.Binary"`. That message goes. Repoint the family at `feat-let-a-sql-device-key-a-binary-column` and change the pattern to what case 70 then fails with: the corpus's third statement inserts a second, distinct value into the keyless `ListBinaryTestTable`, and a key of no columns answers that with *Violation of insert transition for constraint "Key" defined on table "...ListBinaryTestTable"* (measured on an in-memory table with an explicit `key { }`; the device table gives the same engine-side constraint). **This is the one thing that needs a live PostgreSQL server to confirm** - the roll-up is not reachable without one. Confirm it against a cluster if one can be had (`DATAPHOR_TEST_PGSQL`, and see the PostgreSQL section of the root `AGENTS.md`); if not, say in the handoff that the new pattern is reasoned from the engine's constraint message rather than measured in the roll-up, so review knows what to check.
- **`tests/DAE.Server.Tests/LiveDeviceTest.cs`** states in prose, in the remarks on its known-failure constant, that `System.Binary/200` now fails with the 113221 message. That sentence becomes wrong the same way. This fixture stops at its own earlier recorded failure so the case is not in a roll-up here either; correct the prose and say it is reasoned rather than re-measured unless a SQL Server is available.

## Out of scope, deliberately

Making the corpus's case 70 **pass** - a SQL device able to hold a key over a `Binary` column - is `feat-let-a-sql-device-key-a-binary-column` in `backlog/`, filed by this ticket. It needs a column type SQL Server can compare, a device notion of "can be indexed" distinct from "can be compared", and a ruling on whether a comparison a database server evaluates is promised to give D4's answer, which is `tickets/blocked/device-pushdown-comparison-and-order-semantics.md`. None of that is needed to repair this regression, and all of it changes what SQL reaches a customer's database.

Mapping the comparisons for the PostgreSQL device alone - its `bytea` column can be compared and indexed - is not done here either: it would make the same declaration infer a different key on each device, which is a worse surprise than one narrower key everywhere.

## TODO

- Add `public virtual bool SupportsComparison(Plan plan, Schema.IDataType dataType)` to `Schema.Device`, returning `true`, with a comment saying what the answer means for a key; make `SQLDevice.SupportsComparison` an `override`.
- Narrow the inferred key in `Compiler.CompileTableVarKeys`'s `ensureKey` branch to the columns the table variable's device can also compare, guarded on `Schema.BaseTableVar` and on `!plan.InLoadingContext()`, with `plan.EnsureDeviceStarted` before the first device question. Keep `Compiler.EnsureKey` in agreement.
- Leave the `NOTE:` at the inference site described above.
- Build (`dotnet build Dataphor.slnx`) and confirm the three declarations in the table above now compile, and that an explicit `key { Payload }` still raises 113221.
- Add the two statement cases and their four goldens, the inferred-key assertion, and the shared statement-refusal case to the device translation goldens; write the goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read every line of the diff before checking them in.
- Update `docs/migration-notes/d4-language.md`, `docs/migration-notes/extensions-engine.md`, `docs/users-guide/dataphor-service.md` and `docs/architecture/devices.md` as above; run `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py` and the documentation link check.
- Repoint the known-failure family in `LivePGSQLDeviceTest` and correct the prose in `LiveDeviceTest`.
- Targeted tests (fix and implement stages run these and not the suite): `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests|Name=BinaryComparison"` (11 cases and about 13 s at HEAD today, green) and `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest"` (skips with no server configured). Name the filters used in the handoff.
