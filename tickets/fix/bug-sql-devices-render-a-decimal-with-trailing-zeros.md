description: Turning a decimal number held in a SQL Server or PostgreSQL database into text keeps the trailing zeros of the column it was stored in, so a value of one reads back as "1.00000000" where Dataphor itself says "1".
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, src/engine/DAE/Runtime.Instructions/ConversionNodes.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs
repro: verified
----
## The defect

`System.ToString(System.Decimal)` is the fifth map of the family `bug-mssql-device-renders-values-as-text-the-engine-does-not` corrected four of, found while measuring those four and left out of that ticket because it reaches both SQL devices and is its own compatibility surface. Both devices render the column's full stored scale; the engine drops the trailing zeros.

The engine's `DecimalToStringNode` (`src/engine/DAE/Runtime.Instructions/ConversionNodes.cs`) is `decimal.ToString("0.#############################")` - as many decimal places as the value has and no more. Both devices declare a D4 `Decimal` column with a scale of eight by default (`SQLDecimal` in `libraries/SQLDevice/Source/SQLTypes.cs`, `Storage.Scale` defaulting to 8), and both maps hand the column to the database's own number-to-text conversion, which keeps every one of those places.

Measured 2026-12-12, SQL Server 2016 LocalDB and PostgreSQL 16.2:

| value | SQL Server, `Convert(varchar, <column>)` | PostgreSQL, `(<column>)::varchar` | the engine |
|---|---|---|---|
| 1.0 | `1.00000000` | `1.00000000` | `1` |
| 1.5 | `1.50000000` | `1.50000000` | `1.5` |
| 0.128 | `0.12800000` | `0.12800000` | `0.128` |

The SQL Server map is `class "MSSQLDevice.MSSQLToString"`, which is also what `ToString` over an `Integer`, a `Short`, a `Byte` and a `Long` use - and those four are right, `Convert(varchar, <an integer type>)` being exactly what .NET's `int.ToString()` gives - so the class is not the thing to change. The PostgreSQL map is a translation string of its own already.

**`System.Decimal.ReadAsString` is correct on both devices and must not be changed.** The engine's accessor is plain `decimal.ToString()` (`DecimalAsStringReadAccessorNode`), which renders the scale of the value it is given, and a value read out of a `decimal(28,8)` column carries that scale - so `1.00000000` is what the engine answers there too. This is the same deliberate split as `Money`, whose pair carries a comment in each device's script saying why; whichever way this is fixed, `ToString` and `ReadAsString` over a `Decimal` end up differing on purpose and the pair owes the same comment.

## What the corpus says, and why it is not the oracle

Check 994 (`System.ToString_System_Decimal_`) **passes** on both devices today: its recorded expectation is `0.00000000`, `1.00000000`, `128.00000000` and so on - the device's answer, not the engine's. So correcting the maps makes it start failing, which is right rather than a regression, and the ruling on the expectation belongs to `tickets/blocked/device-corpus-expectations-the-engine-contradicts` along with 717, 988 and 996. Record it in both live fixtures' `KnownFailureFamilies` with that ticket as the owner, exactly as those three now are.

This is the fourth check of that kind, which is worth saying out loud in the blocked ticket when it is next touched: the corpus was recorded against a device, so wherever a device disagreed with the engine about an operator, the corpus agrees with the device.

## What a fix has to satisfy

- The text a `ToString` over a device-held `Decimal` column returns is the text the engine returns for the same value, for a whole number, a value with fewer decimal places than the column's scale, a negative value, zero, and a value whose scale is the column's full scale.
- A column whose `Storage.Scale` tag asks for something other than 8 is covered too, 0 included. **A trailing-zero trim is the obvious shape and has a trap at scale 0**: measured on PostgreSQL 16.2, `trim(trailing '0' from (100::numeric(28,8))::varchar)` gives `100.` and a following `trim(trailing '.')` gives `100`, which is right - but a column with no fractional part at all renders `100` with no point, and the same trim then gives `1`. Whatever shape is chosen has to be safe for a column with a scale of 0.
- `FORMAT(<column>, '0.#############################')` on SQL Server takes the engine's own .NET format string and was measured to give `1` and `1.5`; it arrived in SQL Server 2012, below the supported minimum of SQL Server 2022 (plan decisions D15 and Q12), and `System.ToString(System.Money)` now uses the same primitive. PostgreSQL has no equivalent of a .NET format string, so the two devices will not get the same shape.
- **What `FORMAT` costs, measured in review of that ticket** (SQL Server 2016 LocalDB, 2026-12-12, 200,000 values aggregated in one statement, two rounds): `FORMAT(<money>, 'C', 'en-US')` took 2.34 s and 2.48 s where `Convert(varchar, <money>)` took 0.05 s and 0.17 s - about 12 microseconds a row against well under one. That is nothing for a form reading a page of rows and it buys the right answer, so it is not an argument against `FORMAT` here; it is worth knowing before a second map is built on the same primitive, and the note at the `Money` map in `libraries/MSSQLDevice/Source/SystemCatalog.d4` records it.
- `System.Decimal.ReadAsString`, `System.Decimal.AsString` and `System.Decimal.WriteAsString` are unchanged on both devices.
- `System.ToString` over an `Integer`, `Short`, `Byte` or `Long` is unchanged on both devices; only the `Decimal` overload moves.

## What the work owes

A reproduction in each live device fixture - the `Decimal` column added to `EveryRenderingMapReturnsTheTextTheEngineReturns`, which already reads every expectation from the engine at run time and already covers `Date`, `Time`, `DateTime`, `Money` and `Boolean` - a `ToString(Amount)`-shaped column added to the shared `Query.Extend.Time` golden case so the pushdown is pinned, regenerated goldens for both devices, the two `KnownFailureFamilies` entries for check 994, and a migration-note entry on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`, which is the page this family's entries now live on.
