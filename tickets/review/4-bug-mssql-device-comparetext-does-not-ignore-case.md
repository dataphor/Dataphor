description: Dataphor has an operator whose whole job is to compare two pieces of text while ignoring upper and lower case, and for a table held in a SQL Server database it was handed to the database as an ordinary comparison - so on a database set up to care about case it reported that "Alphora" and "ALPHORA" were different text. The comparison now folds case before it is sent.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/TestEnvironment.cs, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, AGENTS.md, tickets/blocked/device-pushdown-comparison-and-order-semantics.md
difficulty: medium
repro: verified
----
## What changed

`System.CompareText(System.String, System.String)` on the SQL Server device was mapped to `class "SQLDevice.SQLCompare"` - the plain comparison, which the database answers with its own collation. It is a `Storage.TranslationString` now that folds both sides, mirroring what the PostgreSQL device has had since 2026-12-11:

```
(case when Upper({0}) = Upper({1}) then 0 when Upper({0}) < Upper({1}) then -1 when Upper({0}) > Upper({1}) then 1 else null end)
```

Nothing else in the map changed: no column type, no stored value, no operator signature, no registered class name.

## The measurement, before and after

Measured 2026-12-12 on SQL Server 2016 LocalDB (13.0.4001.0) by driving the engine over a copied `Libraries` folder - two databases differing in nothing but `collate`, a table on a device in each, `CompareText` over two columns of that table against `CompareText` over the same values written as literals, which the engine evaluates. "CI" is `SQL_Latin1_General_CP1_CI_AS`, the collation a stock SQL Server and every LocalDB instance default to; "CS" is `SQL_Latin1_General_CP1_CS_AS`.

| pair | the engine | device, CI, before | device, CS, before | device, CI, after | device, CS, after |
|---|---|---|---|---|---|
| `"Alphora"`, `"ALPHORA"` | 0 | 0 | **-1** | 0 | **0** |
| `"Four"`, `"Four"` | 0 | 0 | 0 | 0 | 0 |
| `""`, `""` | 0 | 0 | 0 | 0 | 0 |
| `"Alphora"`, `"Alp"` | 4 | 1 | 1 | 1 | 1 |
| `"Alphora"`, `"ora"` | -14 | -1 | -1 | -1 | -1 |
| `"A_B"`, `"ab"` | 29 | -1 | -1 | -1 | -1 |

The first row is the whole of the defect and the whole of the fix. Rows 4 to 6 are the magnitude and the ordering, which `tickets/blocked/device-pushdown-comparison-and-order-semantics` owns and which this ticket deliberately left alone - **their being unchanged is part of the result**, not an omission.

## Why `Upper` where the PostgreSQL device uses `lower`

The ticket asked for a measurement before choosing. On PostgreSQL the direction was recorded as making no difference; on SQL Server it does, so the measurement is worth re-reading rather than re-deriving.

The three pairs the ticket named (`A_B` against `ab`, `[x` against `ax`, `co-op` against `coop`) answer identically under either fold, on both collations. Five other pairs do not, measured on the CS database against the engine's own `String.Compare(..., OrdinalIgnoreCase)`:

| pair | the engine: same text? | folding with `lower` | folding with `Upper` |
|---|---|---|---|
| U+00DF (German sharp s) against `SS` | no | **yes** | no |
| dotless U+0131 against `i` | no | no | **yes** |
| dotted capital U+0130 against `i` | no | **yes** | no |
| final sigma U+03C2 against capital U+03A3 | no | no | **yes** |
| `Strasse` spelled with U+00DF against `STRASSE` | no | **yes** | no |

Three for `Upper`, two for `lower`, measured with the NLS case table `Directory.Build.props` selects for every executable here; under ICU it is four and one, the final sigma being the only row that moves (the engine probe was run both ways - only magnitudes moved, never a sign). `Upper` is also the fold `OrdinalIgnoreCase` itself performs, which is the reason that is a reason rather than a score.

## The gap this leaves, stated plainly

**No fold reproduces the engine's case table, and the shipped `Upper` gets one pinned case wrong.** `tests/libraries/TestFramework.Coverage.Scripts/Documents/Globalization.d4` asserts on the engine that `CompareText(Unicode({ 305 }), 'I')` is not 0 - a dotless i is not an I - and the server's `Upper` makes those two the same text, so that pair answers 0 over a device column. Confirmed on the server directly: `upper(nchar(0x0131)) = upper(N'I')` is true under `SQL_Latin1_General_CP1_CS_AS` and `lower(...)` of the same pair is false.

Nothing fails today: `Globalization.d4` runs with no device at all, and no device-coverage check reaches any of the five pairs. It is recorded in three places rather than fixed - at the map site, in the migration note's `What to do`, and as an appended arm of `device-pushdown-comparison-and-order-semantics`, which owns whether a device owes the engine's answer at all. A reviewer who thinks the direction should have gone the other way has a real argument available, that pinned case being one of `lower`'s two wins; what no fold can do is be right about all five.

## Tests

| Test | What it verifies |
|---|---|
| `LiveDeviceTest.TheDeviceComparesTextIgnoringCaseOnACaseSensitiveDatabase` (new) | The reproduction. On a second database created `collate SQL_Latin1_General_CP1_CS_AS`, `CompareText` over two device columns answers what the engine answers for `"Alphora"` against `"ALPHORA"`. **Demonstrated to fail against the pre-fix device** - `the device answered "-1" where the engine answers "0"` - by swapping the HEAD `AlphoraMSSQLDevice.dll` into the built layout, running it, and swapping back; the layout is build output, so no tracked file was touched. |
| `tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql` (regenerated) | That the device really pushes the folded comparison into the server. Needs no database. Without it, a device that quietly left `CompareText` to the engine would pass the live case against itself. |

Two helpers were added to `TestEnvironment` for the first of those: an `EmptyMSSQLDatabase(databaseName, collation)` overload, and `MSSQLDatabaseComparesTextCaseSensitively`, which asks the server whether `'a' = 'A'` there. The second exists because the first applies `collate` to the create only: a database an earlier run left behind keeps the collation it was made with, and a case that silently ran on a case-insensitive database would be a case that proves nothing - so the case asserts the property and names how to fix it rather than passing.

No new test for the fold direction. It is one `Storage.TranslationString` and the golden already pins its exact text; a case asserting that `Upper` appears in it would be testing the golden.

## What a reviewer should check

- **The one-line map change is the whole behaviour change.** Everything else in the diff is a comment, a documentation entry, a count, or the two test helpers.
- **The comment at the map site is long.** It carries the measurement, the direction decision, the index cost and the two limits folding does not fix - the sibling `lower()` map in `libraries/PGSQLDevice/Source/SystemCatalog.d4` carries the same set, deliberately, so that the two devices read alike. Judge it against that one rather than against a default.
- **The `IString` block was left on the plain comparison**, with a comment saying why. That block sits inside a `/* ... */`: nothing registers it, there is no `System.IString` scalar type in the catalog, and the corpus's own `CompareText(IString, IString)` check (1061) is `false Enabled`. More to the point, `IString` is case-insensitive text, so `iCompare`, `iEqual`, `iLess` and their relatives *in that same block* are case-insensitive operators left on the plain comparison too - whatever restores the type has that to settle for every map there at once, which is a blocked-ticket question and not this one.
- **The corpus count did not move, and that is correct.** `LiveDeviceTest`'s roll-up is 962 applicable cases (210 Type, 752 Operator), 899 passing and 63 failing - the same figures as before the fix, re-measured after it. The corpus's `CompareText` check is 101, and on the case-insensitive collation `DataphorDeviceCoverage` has, it passed against the wrong map as well as against the right one. A paragraph in the fixture's remarks now says so, so that the next reader does not read an unchanged number as nothing having happened.
- **Check 101 records the sign** (`0`, `1`, `-1`), as does the shipped reference page. So the corpus is a witness *against the engine* on the magnitude, which is why narrowing the engine belongs to the ruling and not here. `docs/reference/system-library/operators/System.CompareText.md` was deliberately not edited: it is the published 3.x record.

## Tests run, and what was not run

Build: `dotnet build Dataphor.slnx`, 0 errors.

Targeted, as the project's rules ask of an implement stage, with the filters named so a review can widen them:

- `--filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|Name=Globalization"`, with `DATAPHOR_TEST_MSSQL` set to the LocalDB instance - 23 cases, all passing, 2.4 minutes, the corpus case being 1m44 of it. That case reports its roll-up as a warning, which VSTest shows as Skipped; that is the fixture's own design and not new.
- The same set re-run after the last comment and documentation edits, the corpus left out: 17 cases, all passing, 28 s.
- `Globalization` passed. It is the script that pins `CompareText`'s rule on the engine, and the engine was not touched.

**Not run: `LivePGSQLDeviceTest`.** No PostgreSQL server is configured on this machine and nothing in `libraries/PGSQLDevice` changed. `PGSQLDeviceTranslationGoldenTests` did run, passed, and its goldens are unchanged. `TestEnvironment` is shared with the PostgreSQL fixtures, but both additions there are new members in its SQL Server region and the existing `EmptyMSSQLDatabase(string)` behaviour is unchanged.

**Not attempted: a broader case-sensitive run.** The new case exercises the device against a case-sensitive database only as far as it needs - create table, insert, select. The device survives that much, by hand as well as in the case, but whether the device's own reconciliation and catalog SQL is wholly case-safe is not something this ticket asked or answered. The blocked ticket's newest arm records that two databases differing only in collation is a cheap way to tell a wrong translation apart from a disagreeing collation, if a later ticket wants to use it more widely.

No pre-existing failures were met, so `tickets/.pre-existing-error.md` was not written.

## Housekeeping

- The two hand-measurement databases were dropped. `DataphorDeviceCoverageCaseSensitive`, which the new case creates, is left in place: the fixture's standing rule is that what a device left in a database is the evidence of what it did.
- `AGENTS.md`'s `LiveDeviceTest` entry now says seven more cases and 8 in total, and names the second database and why it exists.
- `tools/docs-migration-notes/README.md`'s entry count moved from 315 to 316, and `pages.tsv` carries the new entry's key. `python tools/docs-migration-notes/check_notes.py` reports 0 errors and `python tools/docs-size-check/check_size.py` reports 0 files over the limit.
- The test log is at `tickets/.logs/bug-mssql-device-comparetext-does-not-ignore-case.test.log`.
