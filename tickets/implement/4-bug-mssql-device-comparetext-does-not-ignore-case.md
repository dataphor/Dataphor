description: Dataphor has an operator whose whole job is to compare two pieces of text while ignoring upper and lower case, but for a table held in a SQL Server database it is handed to the database as an ordinary comparison - so on a database set up to care about case, it reports that "Alphora" and "ALPHORA" are different text.
prereq: bug-mssql-device-renders-values-as-text-the-engine-does-not
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/TestEnvironment.cs, docs/reference/system-library/operators/System.CompareText.md
difficulty: medium
repro: verified
----
## The defect

`libraries/MSSQLDevice/Source/SystemCatalog.d4` maps `System.CompareText(System.String, System.String)` to `class "SQLDevice.SQLCompare"` (line 608), and does the same for `System.IString` (line 720). `SQLCompare` is the plain comparison the database answers with its own collation. D4's `CompareText` is case-insensitive **by definition**, not by collation - `tests/libraries/TestFramework.Coverage.Scripts/Documents/Globalization.d4` states that rule and pins it on the engine, and the shipped reference page `docs/reference/system-library/operators/System.CompareText.md` states the contract as -1, 0 or 1.

So the map asks the database a different question than the one D4 asked, and whether the answer comes back right is down to how the database happens to be configured.

Measured 2026-12-11 on SQL Server 2016 LocalDB, by writing the pairs into a table on the device and comparing `CompareText` over that table with `CompareText` over the same values written as literals. Two databases, differing only in collation:

| pair | device, default `SQL_Latin1_General_CP1_CI_AS` | device, `SQL_Latin1_General_CP1_CS_AS` | the engine |
|---|---|---|---|
| `"Alphora"`, `"ALPHORA"` | `0` | **`-1`** | `0` |
| `"Four"`, `"Four"` | `0` | `0` | `0` |
| `""`, `""` | `0` | `0` | `0` |
| `"Alphora"`, `"Alp"` | `1` | `1` | `4` |
| `"Alphora"`, `"ora"` | `-1` | `-1` | `-14` |
| `"A_B"`, `"ab"` | `-1` | `-1` | `29` |

The first row is the defect, and the second column is the whole of it: **on a case-sensitive database the device answers that `"Alphora"` and `"ALPHORA"` are not the same text, where the engine answers that they are.** On the default case-insensitive collation the wrong map gives the right sign, which is why nothing has caught it: device-coverage check 101 passes today, and `tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql` records the unfolded SQL without anything objecting to it. That is exactly the shape `tickets/blocked/device-pushdown-comparison-and-order-semantics` warns about - an answer that is right by accident of configuration - and the prediction that paragraph made about this device is now a measurement.

**The identical defect was fixed on the PostgreSQL device on 2026-12-11**, by `bug-pgsql-device-operator-coverage-failures`, where the collation is case-sensitive by default so the wrong sign showed up immediately. The map there became a `Storage.TranslationString` carrying `SQLCompare`'s own case expression over `lower()` of each side, and that device now generates `case when lower(<left>) = lower(<right>) then 0 when lower(<left>) < lower(<right>) then -1 when lower(<left>) > lower(<right>) then 1 else null end`. That is the shape to mirror, with whichever of `lower()` or `upper()` this server prefers.

## What is deliberately *not* in scope

Two of the disagreements in that table are not this ticket's, and a fix that chased them would be wrong:

- **The magnitudes.** The device answers -1, 0 or 1 and the engine answers the difference between the first differing characters (`String.Compare(…, StringComparison.OrdinalIgnoreCase)`, which folds to upper case - hence `29` for `"A_B"` against `"ab"`, which is `'_'` (95) less `'B'` (66)). The shipped reference page says -1, 0 or 1, so **the device's magnitude is the documented contract and the engine's is the outlier.** `device-pushdown-comparison-and-order-semantics` carries that, with the note that narrowing the engine's node would change a D4 operator's semantics and so belongs to a ruling.
- **The ordering.** `"A_B"` against `"ab"` differs in *sign*, both before and after folding, because the database's collation puts the underscore before any letter and the engine compares character codes. Folding case buys D4's equality and nothing at all about D4's ordering - measured on PostgreSQL when that fix shipped, and the same holds here. That is the ordering half of the same blocked ticket.

So the target is narrow and it is worth saying out loud: **make the map ignore case.** Leave the magnitude and the ordering alone.

## Two costs to record rather than discover later

- **Folding both sides costs the column's own index.** A comparison over `lower(<column>)` cannot use an index on `<column>`; an expression index over `lower(<column>)` (SQL Server: a computed column with an index on it) is the way back. Nothing in this repository indexes on `CompareText` and no slowdown has been quantified on either device. The PostgreSQL map carries a `NOTE:` at the site saying exactly that; put the same note here so the two devices read alike.
- **The fold direction.** The engine folds to upper case. On PostgreSQL 16.2 `lower()` and `upper()` were measured to give identical answers for every pair that could tell them apart, because the ordering is the collation's rather than ordinal - so direction bought nothing there. If it is cheap, measure the same three pairs (`A_B` against `ab`, `[x` against `ax`, `co-op` against `coop`) on SQL Server before choosing, and say what you found. If it is not cheap, choose `upper()` for agreement with the engine and say that is why.

## Tests owed

The hard part of this one is that the defect is invisible on the collation a stock LocalDB gives you, so a test on that collation proves nothing.

- **The reproduction needs a case-sensitive database.** What was done by hand: `create database [DevCS] collate SQL_Latin1_General_CP1_CS_AS`, then the same registration the live fixture does, then compare `CompareText` over a device table with `CompareText` over literals. In the suite that means a second database beside `DataphorDeviceCoverage` - `TestEnvironment` already owns every connection string and `EmptyMSSQLDatabase` already creates a database, so a collation argument on that helper plus a case in `LiveDeviceTest` is the shape. It costs a second server instance and a second set of libraries, which is not free; if you decide against it, say so explicitly in the handoff and lean on the golden below, and leave a `NOTE:` at the map site recording that the live case cannot see this defect on a case-insensitive collation.
- **The golden is the cheap guard and it needs no server at all.** `tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql` records what this device emits for `CompareText` today, unfolded, so changing the map fails it until it is regenerated (`DATAPHOR_UPDATE_DEVICE_GOLDENS=1`, which rewrites the files and fails the run anyway). After the change, that file *is* the assertion that the device folds case before comparing - which is the thing a future edit would break.

## TODO

- Measure first, on both collations, so the before and after are both real. Create two databases differing only in `collate`, drive the engine over a copied `Libraries` folder against each, and reproduce the table above. The route is in `AGENTS.md` and the project memory.
- Decide `lower()` or `upper()`, measuring the three pairs above if that is cheap, and say which and why.
- Replace the `System.CompareText(System.String, System.String)` map (line 608) and the `System.IString` one (line 720) with a `Storage.TranslationString` that folds both sides, mirroring the PostgreSQL device's shape. Check whether the `IString` map should fold at all: `IString` is already case-insensitive text, so the right answer there may be to leave it on the plain comparison and say so in a comment.
- Put the index-cost `NOTE:` at the site, matching the PostgreSQL one.
- Regenerate `Query.Restrict.CompareText.sql` and read the new file to confirm it says what you intended.
- Add the case-sensitive live case, or record the decision not to.
- Add a migration note: `CompareText` over a column on a SQL Server device now ignores case whatever the database's collation says, and loses the plain index on that column. `Look for` can name `CompareText(` together with a device-held table. Run `python tools/docs-migration-notes/check_notes.py` after.
- Re-measure the corpus. Check 101 passes before and after; the point of this ticket is not a corpus count, and the handoff should say that plainly so the next stage does not read an unchanged number as nothing having happened.
- Targeted tests: `LiveDeviceTest`, `MSSQLDeviceTranslationGoldenTests`, `DeviceTranslationGoldenTests`, and `LivePGSQLDeviceTest` plus `PGSQLDeviceTranslationGoldenTests` if anything shared changes. Name the filters in the handoff.
