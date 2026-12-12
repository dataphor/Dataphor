description: Turning a decimal number held in a SQL Server or PostgreSQL database into text keeps the trailing zeros of the column it was stored in, so a value of one reads back as "1.00000000" where Dataphor itself says "1".
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tickets/blocked/device-corpus-expectations-the-engine-contradicts.md
difficulty: medium
repro: verified
----
## The defect

`System.ToString(System.Decimal)` is the fifth map of the family `bug-mssql-device-renders-values-as-text-the-engine-does-not` corrected four of (now in `tickets/complete/`). Both SQL devices render the column's full stored scale where the engine drops the trailing zeros.

The engine's `DecimalToStringNode` (`src/engine/DAE/Runtime.Instructions/ConversionNodes.cs:1458`) is `decimal.ToString("0.#############################")` - as many decimal places as the value has and no more. Both devices declare a D4 `Decimal` column with a scale of eight by default (`SQLDecimal` in `libraries/SQLDevice/Source/SQLTypes.cs`, `Storage.Scale` defaulting to 8), and both maps hand the column to the database's own number-to-text conversion, which keeps every one of those places: `class "MSSQLDevice.MSSQLToString"` - that is, `Convert(varchar, {0})` - at `libraries/MSSQLDevice/Source/SystemCatalog.d4:774`, and `Storage.TranslationString = "({0})::varchar"` at `libraries/PGSQLDevice/Source/SystemCatalog.d4:717`.

The engine side was re-measured in-process on 2026-12-12 (`dataphor d4 eval --in-process`, `ToString(Decimal(...))`), and both device sides against SQL Server 2016 LocalDB and the local PostgreSQL 16.2 cluster the same day:

| value in a `decimal(28,8)` column | SQL Server, `Convert(varchar, <column>)` | PostgreSQL, `(<column>)::varchar` | the engine |
|---|---|---|---|
| 1.0 | `1.00000000` | `1.00000000` | `1` |
| 1.5 | `1.50000000` | `1.50000000` | `1.5` |
| 0.128 | `0.12800000` | `0.12800000` | `0.128` |
| -1.0 | `-1.00000000` | `-1.00000000` | `-1` |
| 0 | `0.00000000` | `0.00000000` | `0` |
| 1000.5 | `1000.50000000` | `1000.50000000` | `1000.5` |
| 0.00000001 | `0.00000001` | `0.00000001` | `0.00000001` |

The SQL Server map's class is also what `ToString` over an `Integer`, a `Short`, a `Byte` and a `Long` use - and those four are right, `Convert(varchar, <an integer type>)` being exactly what .NET's `int.ToString()` gives - so the class is not the thing to change; only the `Decimal` overload moves off it. The PostgreSQL map is a translation string of its own already.

## The fix, measured on both servers

Both shapes were measured against the engine's own answer for thirteen values, on SQL Server 2016 LocalDB and PostgreSQL 16.2, on 2026-12-12. Every value agreed, character for character.

**SQL Server** - `FORMAT({0}, '0.#############################', 'en-US')`. The format string is the engine's own, so there is nothing to keep in step by hand beyond the one string. `FORMAT` arrived in SQL Server 2012, below this release's supported minimum of SQL Server 2022 (plan decisions D15 and Q12), and `System.ToString(System.Money)` at line 772 already uses the same primitive.

**PostgreSQL** - `trim_scale({0})::varchar`. `trim_scale` removes a numeric's trailing fractional zeros without changing its value, so the cast then renders exactly the digits the value has. It was added in PostgreSQL 13 and **measured working on a PostgreSQL 13.0 cluster as well as on 16.2**, against a supported minimum of PostgreSQL 14 (D15), so there is no supported server on which the map registers and then fails at run time.

Measured results for both, over a `decimal(28,8)` column:

| value | SQL Server `FORMAT(..., 'en-US')` | PostgreSQL `trim_scale(...)::varchar` | the engine |
|---|---|---|---|
| 1.0 | `1` | `1` | `1` |
| 1.5 | `1.5` | `1.5` | `1.5` |
| 0.128 | `0.128` | `0.128` | `0.128` |
| -1.0 | `-1` | `-1` | `-1` |
| 0 | `0` | `0` | `0` |
| 0.00000001 | `0.00000001` | `0.00000001` | `0.00000001` |
| 123.456 | `123.456` | `123.456` | `123.456` |
| -0.5 | `-0.5` | `-0.5` | `-0.5` |
| 1000.5 | `1000.5` | `1000.5` | `1000.5` |
| 99999999999999999999.12345678 | unchanged | unchanged | unchanged |

Three more things were measured rather than assumed, each of which rules out an alternative or pins a detail the implementation has to carry:

- **Other scales, scale 0 included.** A `decimal(28,0)` column holding 100, 0 and -7 renders `100`, `0` and `-7` under both shapes, which is the engine's answer. A `decimal(28,10)` column holding 1.0123456789 and 1.0 renders `1.0123456789` and `1`, and a `decimal(5,2)` column holding 1.00, 1.50, -0.05 and 0.00 renders `1`, `1.5`, `-0.05` and `0`. So a column whose `Storage.Scale` tag asks for something other than 8 is covered with no special case.
- **The trailing-zero trim the fix ticket warned about is confirmed wrong and is not the shape to use.** On PostgreSQL 16.2, `trim(trailing '.' from trim(trailing '0' from (<column>)::varchar))` over a `decimal(28,0)` column turns 100 into `1` and 0 into the empty string, because such a column renders with no decimal point for the trim to stop at. `trim_scale` has no such case: it works on the numeric, not on its text.
- **Nil propagates under both shapes.** `FORMAT(Convert(decimal(28,8), null), '0.#############################', 'en-US')` is null, and `trim_scale(null::decimal(28,8))::varchar` is null, so a nil column reads back as a nil String as it does today.

### The `'en-US'` argument is not decoration

`FORMAT` with no culture argument uses the session's own language. Measured on the same server: `FORMAT(Convert(decimal(28,8), 1.5), '0.#############################', 'de-DE')` is `1,5`. So the map must name `'en-US'` explicitly, exactly as the `Money` map at line 772 does, and it carries the same caution those maps carry - the engine renders in the *process* culture, so the two agree only while that is en-US. Say so in the comment and point at the existing note rather than restating it.

### What `FORMAT` costs

Measured in the review of the `Money` arm, on SQL Server 2016 LocalDB on 2026-12-12 over 200,000 values aggregated in one statement, two rounds: `FORMAT(<money>, 'C', 'en-US')` took 2.34 s and 2.48 s where `Convert(varchar, <money>)` took 0.05 s and 0.17 s - about 12 microseconds a row against well under one. That is nothing for a form reading a page of rows and it buys the right answer. It is already recorded in the `NOTE:` at the `Money` map; this is the second map built on the same primitive, so the comment at the new map should refer to that note rather than repeat the figures.

## What must not change

- **`System.Decimal.ReadAsString` is correct on both devices and must stay as it is** (`libraries/MSSQLDevice/Source/SystemCatalog.d4:69`, `libraries/PGSQLDevice/Source/SystemCatalog.d4:35`). The engine's accessor is plain `decimal.ToString()` (`DecimalAsStringReadAccessorNode` in `src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs:272`), which renders the scale of the value it is given. Measured in-process on 2026-12-12: `Decimal.ReadAsString(Decimal(1.0))` is `1.0` and `Decimal.ReadAsString(Decimal(1.00000000))` is `1.00000000`, so a value read out of a `decimal(28,8)` column really is `1.00000000` on the engine side too. This is the same deliberate split as `Money`, whose pair carries a comment in each device's script saying why, and `ToString` and `ReadAsString` over a `Decimal` end up differing on purpose - so the pair owes the same comment in both scripts: a short note at the `ReadAsString` map saying the two renderings differ because the two engine nodes differ, and a line at the new `ToString` map pointing back to it.
- `System.Decimal.AsString` and `System.Decimal.WriteAsString` on both devices.
- `System.ToString` over an `Integer`, `Short`, `Byte` or `Long` on both devices. On the SQL Server device these share the `MSSQLDevice.MSSQLToString` class with the map being moved, so the class itself stays and only the `Decimal` line changes.

## The ToIString question is settled: there is nothing to do

`libraries/MSSQLDevice/Source/SystemCatalog.d4:890` maps `System.ToIString(System.Decimal)` onto the same `MSSQLToString` class, which looks at first like a sixth map with the same defect. It is not reachable. Measured on 2026-12-12 with the in-process engine: `ToIString(Decimal(1.0))` fails to compile with *Unable to resolve operator reference "ToIString" with signature "(System.Decimal)"*, both on a bare server and after `System.RegisterLibrary('MSSQLDevice')`, so no D4 expression can select that map. The engine declares `ToIString` only over a `String` (`StringToIStringNode`), the device-coverage corpus's own `System.ToIString_System_Decimal_` check is recorded `false Enabled` and never runs, and the PostgreSQL device has no such map at all. **Leave it alone** - it is dead catalog data, not a latent defect, and taking it out is a change to a registered operator map that this ticket has no reason to make.

## What the corpus says, and why it is not the oracle

Check 994 (`System.ToString_System_Decimal_`) **passes** on both devices today: its recorded expectation is `0.00000000`, `1.00000000`, `128.00000000` and so on - the device's answer, not the engine's. So correcting the maps makes it start failing, which is right rather than a regression, and the ruling on the expectation belongs to `tickets/blocked/device-corpus-expectations-the-engine-contradicts` along with 717, 988 and 996.

The check's own failure message is `ToString(Decimal) failed.`, which none of the patterns already in either fixture matches, so each needs a new entry of its own - the same shape as the `ToString(Money)` and `ToString(Boolean)` entries beside it:

```csharp
(
    // Case 994, of the same family: the corpus records the device's full stored scale ... where the engine's
    // DecimalToStringNode drops the trailing zeros. ...
    "device-corpus-expectations-the-engine-contradicts",
    new Regex(@"ToString\(Decimal\) failed", RegexOptions.CultureInvariant)
),
```

This is the fourth check of that kind, which the fix ticket asked be said out loud in the blocked ticket: the corpus was recorded against a device, so wherever a device disagreed with the engine about an operator, the corpus agrees with the device. Append that as an arm of the blocked ticket's first arm, with check 994 named beside 717, 988 and 996 - do not file a new ticket for it.

## What the work owes in tests

Both reproductions are additions to cases that already exist and already read every expectation from the engine at run time, so neither invents an oracle.

**A `Decimal` column in each live fixture's rendering case** - `EveryRenderingMapReturnsTheTextTheEngineReturns` in `tests/DAE.Server.Tests/LiveDeviceTest.cs:693` and `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs:831`. Both build their table from a shared row tuple and a column list:

- The rendering table is declared `{ ID : Integer, Calendar : Date, Clock : Time, Stamp : DateTime, Amount : Money, Flag : Boolean, key { ID } }` in both fixtures - note that `Amount` there is the **Money** column, so the new one needs a different name; `Quantity : Decimal` reads clearly beside it.
- Add the value to the `RenderingRows` tuple in both fixtures and to the `String.Format` that builds each row, and add `("Quantity", row.Quantity, RenderingOperators)` to the column list so **both** `ReadAsString` and `ToString` are asked - the accessor is deliberately unchanged, and asking it is what would notice a later change that collapsed the pair.
- The values the fix has to satisfy are a whole number, a value with fewer decimal places than the column's scale, a negative value, zero, and a value at the column's full scale. There are four rows, so one of those five has to ride on an existing row or a fifth row is needed; both fixtures' rows are independent of each other, and the PostgreSQL fixture's rows already differ from the SQL Server one's (that device's `Date` and `DateTime` range begins before 1753). Say in the remarks which value is which case, as the existing comment on `RenderingRows` does for the four amounts.
- Update each case's summary and remarks: they say "Nine maps over five column types" and name the format strings the specification lives in. It becomes eleven maps over six column types, and the `Decimal` line is `decimal.ToString()` for the accessor and `decimal.ToString("0.#############################")` for the conversion.

**A `ToString(Amount)` column in the shared `Query.Extend.Time` golden case** (`tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs:553`), which is the half of the pair that pins the map is really pushed into the server rather than quietly left to the engine. `Table.AllTypes` already has `Amount : Decimal` beside `Price : Money`, so this is one more extend column: `ToString(Amount) TA` beside the existing `ToString(Price) TM`. Add `ReadAsString(Amount) RA` with it, mirroring `ReadAsString(Price) RM`, so the golden records both halves of the deliberate split and a later change that collapsed them would move the file. Extend the comment above the case, which currently says "The nine rendering columns - S, TC, RS, TS, RD, TD, RM, TM and TB", to name the two new ones and why a `Decimal` pair is there.

Then regenerate both goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and **read every difference** - an update run always fails on purpose so it cannot be mistaken for a passing one. The two files are `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` and `tests/goldens/devices/PGSQL/Query.Extend.Time.sql`, and the only changes either should show are the two new select-list columns:

- MSSQL: `Convert(varchar, "T1"."Amount") as "RA", FORMAT("T1"."Amount", '0.#############################', 'en-US') as "TA"`
- PGSQL: `("T1"."Amount")::varchar as "RA", trim_scale("T1"."Amount")::varchar as "TA"`

Anything else that moves is a finding, not a regeneration.

## Migration note

The change is one an application can notice - text it stored, compared, parsed or displayed changes - so it owes an entry on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`, which is the page this family's entries already live on (2,669 words measured 2026-12-12, against a 4,000-word cap, so there is room). Four things the entry has to carry, beyond what the table's columns ask for:

- It is **both** SQL devices, unlike the four entries before it.
- The `Look for` cell: `ToString(` is the literal, and the entry should say that nothing distinguishes a call over a device-held `Decimal` column from one over a value the engine holds, so the device the table variable lives in is what to read next to each hit - the same wording the character-counting entry uses.
- Operator maps are catalog data under the device's `DAE.Registered` tag, so a catalog built before this change keeps the old text; the new text arrives with a catalog rebuild from the application's scripts or with dropping and re-creating the device.
- `Decimal.ReadAsString` is deliberately unchanged and still renders the column's full scale, so an application reading a `Decimal` through the representation's accessor sees no change at all. That asymmetry is the thing most likely to be read as a bug, so the entry should state it.

Run `python tools/docs-migration-notes/check_notes.py` after adding it.

## TODO

- Change `System.ToString(System.Decimal)` on the SQL Server device (`libraries/MSSQLDevice/Source/SystemCatalog.d4:774`) from `class "MSSQLDevice.MSSQLToString"` to `Storage.TranslationString = "FORMAT({{0}}, '0.#############################', 'en-US')"`, keeping the `DAE.IsSystem` tag and the file's tabs, CRLF endings and byte-order-mark state.
- Change `System.ToString(System.Decimal)` on the PostgreSQL device (`libraries/PGSQLDevice/Source/SystemCatalog.d4:717`) to `Storage.TranslationString = "trim_scale({{0}})::varchar"`, same care with the bytes.
- Comment both new maps: what the shape gives and why, the measured version floor (`FORMAT` since SQL Server 2012 against a minimum of 2022; `trim_scale` since PostgreSQL 13, measured on 13.0, against a minimum of 14), the `'en-US'` culture caution on the SQL Server side pointing at the existing `Money` note for the cost figures, and on both sides a line saying the `ReadAsString` sibling renders differently on purpose.
- Add the matching short note at `System.Decimal.ReadAsString` in both scripts saying the pair differs because the two engine nodes differ - the same thing the `Money` pair's note says, in each script.
- Leave `System.ToIString(System.Decimal)` (`libraries/MSSQLDevice/Source/SystemCatalog.d4:890`), `System.Decimal.AsString`, `System.Decimal.WriteAsString`, `System.Decimal.ReadAsString` and the four integer `ToString` maps untouched.
- Add a `Quantity : Decimal` column to the rendering case in `tests/DAE.Server.Tests/LiveDeviceTest.cs` and `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, with both rendering operators asked of it, values covering the five cases above, and the summary and remarks of each case updated.
- Add `ReadAsString(Amount) RA` and `ToString(Amount) TA` to the `Query.Extend.Time` case in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` and extend the comment above it.
- Regenerate both `Query.Extend.Time.sql` goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read every difference before committing.
- Add a `KnownFailureFamilies` entry for check 994 in both live fixtures, owned by `device-corpus-expectations-the-engine-contradicts`, matching `ToString\(Decimal\) failed`.
- Append check 994 to the first arm of `tickets/blocked/device-corpus-expectations-the-engine-contradicts.md`, beside 717, 988 and 996, with the one-line observation that this is the fourth check where the corpus agrees with a device against the engine because it was recorded against a device.
- Add the migration-note entry and run `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests with a filter naming only what this ticket touches: `DeviceTranslationGoldenTests` for the goldens, and `LiveDeviceTest` and `LivePGSQLDeviceTest` for the live halves. A SQL Server is `sqllocaldb start MSSQLLocalDB` and `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`; a PostgreSQL server costs about a minute to make locally with the installed PostgreSQL 16 binaries (`initdb` a trust-auth cluster on a spare port and point `DATAPHOR_TEST_PGSQL` at it) - do not skip the PostgreSQL half, it is half the change. Name the filters used in the handoff.
