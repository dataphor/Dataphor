description: Turning a decimal number held in a SQL Server or PostgreSQL database into text kept the trailing zeros of the column it was stored in, so a value of one read back as "1.00000000" where Dataphor itself says "1". Both devices now answer what Dataphor answers.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, tickets/blocked/device-corpus-expectations-the-engine-contradicts.md
difficulty: medium
----
## What changed

`System.ToString(System.Decimal)` is the fifth map of the `bug-mssql-device-renders-values-as-text-the-engine-does-not` family, and the first of them that was wrong on *both* SQL devices. Both declare a D4 `Decimal` column as a `decimal(28, 8)` unless a `Storage.Scale` tag says otherwise, and both handed the column to the database's own number-to-text conversion, which renders every one of those eight places. The engine's `DecimalToStringNode` is `decimal.ToString("0.#############################")` - as many decimal places as the value has and no more.

- **SQL Server** (`libraries/MSSQLDevice/Source/SystemCatalog.d4`): the map moved off `class "MSSQLDevice.MSSQLToString"` onto a `Storage.TranslationString` of `FORMAT(<arg>, '0.#############################', 'en-US')`. The class itself stays - the `Integer`, `Short`, `Byte` and `Long` maps share it and are correct.
- **PostgreSQL** (`libraries/PGSQLDevice/Source/SystemCatalog.d4`): the translation string went from `(<arg>)::varchar` to `trim_scale(<arg>)::varchar`.
- Both maps carry a comment saying what the shape gives, the version floor, and (SQL Server only) why `'en-US'` is spelled out; both point at the existing `Money` note for what `FORMAT` costs rather than repeating the figures.
- A short note went in at `System.Decimal.ReadAsString` in **both** scripts, because that accessor is correct as it is and is now deliberately unlike its `ToString` sibling: the engine's accessor node is plain `decimal.ToString()`, which renders the scale of the value it is handed.
- `System.ToIString(System.Decimal)`, `System.Decimal.AsString`, `System.Decimal.WriteAsString`, `System.Decimal.ReadAsString` and the four integer `ToString` maps are untouched, as the ticket required.

## Measured, on this machine, 2026-12-12

In-process engine (`dataphor d4 eval --in-process`), `ReadAsString` then `ToString`, over literals carrying eight decimal places: `1.00000000` gives `1.00000000` and `1`; `-0.50000000` gives `-0.50000000` and `-0.5`; `0.00000000` gives `0.00000000` and `0`; `0.00000001` gives `0.00000001` and `0.00000001`; `1000.50000000` gives `1000.50000000` and `1000.5`.

Over a `decimal(28, 8)` column, on SQL Server 2016 LocalDB and on PostgreSQL 16.2, seven values (`1.0`, `-0.5`, `0`, `0.00000001`, `1000.5`, `0.128`, `123.456`): the old shapes render the full eight places (`1.00000000`, `-0.50000000`, `0.00000000`, and so on) and both new shapes render exactly what the engine renders, character for character. A nil column is nil under both new shapes.

## Tests, and what each one verifies

- **`LiveDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns`** and **`LivePGSQLDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns`** gained a `Quantity : Decimal` column, asked of **both** rendering operators. Each reads its expectation from the engine at run time, so neither invents an oracle. What they verify: that `ToString(Decimal)` and `ReadAsString(Decimal)`, as the device answers them from a real server, say what the engine says - and because `ReadAsString` is asked too, a later change that collapsed the deliberately-different pair onto one shape fails here. Values cover a whole number, a value with fewer decimal places than the column's scale, a negative value, zero, and a value at the column's full scale: four rows on the SQL Server side (one row carrying the negative and the fewer-places cases together) and five on the PostgreSQL side.
- **`DeviceTranslationGoldenTests`, case `Query.Extend.Time`** gained `ReadAsString(Amount) RA` and `ToString(Amount) TA` beside the existing `Price` pair. What it verifies: that each device really does *push* both maps into the server rather than quietly leaving the rendering to the engine - without which the live cases above could pass against themselves. Both goldens were regenerated with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and every difference read: 42 files written per device, exactly two files changed, each by the two new select-list columns and nothing else.
- **A `KnownFailureFamilies` entry in each live fixture**, owned by `device-corpus-expectations-the-engine-contradicts`, matching the roll-up text `ToString(Decimal) failed`. Not a test of the fix: it is what keeps the corpus check this fix makes fail attributed to the ticket that owns the ruling. Each fixture asserts that every pattern matches something, so both entries are confirmed to match a real failure line.

No other test was added. The accessor, the three untouched maps and the class that stays are covered by what is already there.

## The one non-obvious thing in the test change

Each `Quantity` literal is written with the column's own eight decimal places - `1.00000000`, not `1.0`. That is deliberate and the remarks in both fixtures say so. The probe applies the operator to the literal to get the engine's answer, and `ReadAsString` renders the scale of the value it is handed: a literal written `1.0` would make the engine answer `1.0` where the `decimal(28, 8)` column answers `1.00000000`, and the case would report a disagreement that is not one. A reviewer changing one of those values has to keep the eight places.

## One correction to carry forward: the corpus check is 992, not 994

The implement ticket, and the earlier append on the blocked ticket, named check **994**. Measured from both fixtures' own roll-ups on 2026-12-12, the line reads *Device Case **992** failed (Operator System.ToString_System_Decimal_/1): ToString(Decimal) failed.* Checks 717, 988 and 996 are confirmed at the ids the existing comments give, so only this one was misread. The fixtures' new comments say 992, and the blocked ticket carries a new arm stating the correction, the check's status as the fifth of arm one, and the one-line observation the fix stage asked for: this is the fourth check (717, 988, 996, 992) where the corpus agrees with a *device* against the engine, because the corpus was recorded against a device. No new ticket was filed for it.

Roll-up counts, re-measured here: **SQL Server 962 apply, 899 pass, 63 fail** (900 and 62 before this landed) and **PostgreSQL 936 apply, 769 pass, 167 fail** (770 and 166 before). One check moved on each device, and it is 992.

## Migration note

One row added to `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md` with its `pages.tsv` line (key `4a0702e64f41`). It says that this is both devices, that operator maps are catalog data under the device's `DAE.Registered` tag so a catalog built before the change keeps the old text until a rebuild or a device re-create, and that `Decimal.ReadAsString` is deliberately unchanged - that asymmetry being the thing most likely to be read as a defect. The `Look for` cell is `ToString(`, with the "nothing distinguishes a call over a device-held column from one over a value the engine holds" wording in the *What to do* cell, as the character-counting entry has it. `python tools/docs-migration-notes/check_notes.py` reports 319 entries on 30 pages and 0 errors; `python tools/docs-size-check/check_size.py` reports 56 files and 0 over the limit.

## Known gaps, honestly

- **Scales other than 8 are measured by hand only, in the fix stage, and nothing automated covers them.** The live fixtures declare a plain `Decimal`, so every automated assertion here is over a `decimal(28, 8)`. The implement ticket records a hand measurement at scales 0, 2 and 10 agreeing with the engine; I did not re-measure those, and the "thirteen values at column scales 0, 2, 8 and 10" sentence in the two map comments and in the migration note is the fix stage's measurement, not this stage's. Review may want to re-measure before letting that sentence stand, or to decide the gap is worth a `NOTE:` at the maps saying no test covers a non-default `Storage.Scale`. I left no tripwire for it rather than pre-empt that call.
- **`trim_scale` on PostgreSQL 13.0 is also the fix stage's measurement.** I verified on 16.2 only. PostgreSQL 12, 13 and 16 binaries are all installed on this machine, so a 13 cluster is about a minute's work if review wants the version floor re-measured.
- **What `FORMAT` costs** is the `Money` arm's measurement, referenced rather than repeated, and was not re-measured here.
- The `'en-US'` culture caution is inherited from the `Money` and date maps and is unchanged in kind: engine and device agree only while the process culture is en-US.

## How to re-run what this stage ran

A SQL Server is `sqllocaldb start MSSQLLocalDB` with `DATAPHOR_TEST_MSSQL` set to a connection string naming that LocalDB instance with integrated security. A PostgreSQL server is an `initdb` of a trust-auth cluster on a spare port from the installed PostgreSQL 16 binaries, with `DATAPHOR_TEST_PGSQL` pointed at it (`Host=127.0.0.1;Port=<port>;Username=postgres;Password=<anything>`). Do not skip the PostgreSQL half - it is half the change, and the two devices take different SQL.

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGolden|FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest"
```

That is the filter this stage ran after the golden regeneration: **41 tests, 39 passed, 2 reported as skipped**, the two being `TheDeviceCoverageCorpusRunsAgainstTheServer` on each device, which reports its roll-up as an NUnit warning and so is recorded as skipped rather than passed. That is its normal green outcome, not a skip - read the roll-up in the console output. A faster confirmation of the fix alone is `--filter "FullyQualifiedName~EveryRenderingMapReturnsTheTextTheEngineReturns|FullyQualifiedName~EveryGeneratedStatementMatchesItsGolden"`: four tests in about 36 s, all green here.

Review's own run should be one ring wider. The filter above already takes every other fixture in both live device test classes; the neighbours worth adding are the engine-side `Decimal` coverage scripts, since the engine's `DecimalToStringNode` is the specification both maps are now written against - it was read in this stage, not changed.
