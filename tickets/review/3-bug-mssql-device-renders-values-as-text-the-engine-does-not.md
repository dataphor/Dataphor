description: Review the fix that makes a SQL Server device turn an amount of money, a yes/no value and a unique identifier into the same text Dataphor itself produces, instead of three different answers.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/SQLDevice/Source/SQLOperators.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/MSSQL/Query.Extend.Guid.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
----
## What landed

Four maps of `libraries/MSSQLDevice/Source/SystemCatalog.d4` gave an answer the engine does not give for the same operator. All four are corrected, each with a comment at its site saying what the engine answers and why the correction has the shape it does.

| map | what it emitted | what it emits now |
|---|---|---|
| `System.ToString(System.Money)` (line 708) | `class "MSSQLDevice.MSSQLToString"`, i.e. `Convert(varchar, <column>)` | `Storage.TranslationString = "FORMAT({0}, 'C', 'en-US')"` |
| `System.ToString(System.Boolean)` (line 716) | `class "SQLDevice.SQLBooleanToString"`, which rendered `'False'` and `'True'` | the same class, which renders `'false'` and `'true'` now |
| `System.Guid.ReadValue` (line 241) | `class "SQLDevice.SQLScalarReadAccessor"`, the column uncast | `Storage.TranslationString = "Convert(varchar(36), Lower({0}))"` |
| `System.NameFromGuid` (line 248) | `Replace(Lower({0}), '-', '_')` | `('Object_' + Replace(Lower({0}), '-', '_'))` |

Left exactly as they were, as the ticket required: `System.Money.ReadAsString`, the commented-out `System.Boolean.ReadAsString`, `System.ToString(System.Guid)`, `System.Guid.AsString`, and the four other `MSSQLToString` registrations (`Integer`, `Short`, `Byte`, `Long`).

**The Boolean arm went to the shared class rather than to this device's map, and that widens the change to the PostgreSQL device.** The ticket asked for this to be checked before choosing: `SQLDevice.SQLBooleanToString` is registered by both SQL devices for `System.ToString(System.Boolean)`, and the PostgreSQL device was answering the same capitalised text, so the other one was not right and a map change on this device alone would have left the same defect standing next door. The class is in `libraries/SQLDevice/Source/SQLOperators.cs` and carries the reasoning and the measurement. It is also what the SQL Server device registers for `System.ToIString(System.Boolean)`; an `IString` comparison folds case so no comparison changes, but the text an application reads back does.

## Measured before and after, by hand

Both states driven through `dataphor d4 run --in-process` over a copied `Libraries` folder against SQL Server 2016 LocalDB, one instance and database per state, with the four values written to a device table and each operator compared against the same operator over the same value as a literal - which a literal makes the engine evaluate. The scripts are gone with the scratchpad; the figures are the evidence.

| probe | before | after | the engine |
|---|---|---|---|
| `ToString($98.60)` | `98.60` | `$98.60` | `$98.60` |
| `ToString(-$1.00)` | `-1.00` | `($1.00)` | `($1.00)` |
| `ToString($1000.50)` | `1000.50` | `$1,000.50` | `$1,000.50` |
| `ToString($0.128)` | `0.13` | `$0.13` | `$0.13` |
| `ReadAsString($98.60)` | `98.60` | `98.60` | `98.60` |
| `ToString(true)` | `True` | `true` | `true` |
| `ToString(false)` | `False` | `false` | `false` |
| `Guid.ReadValue` | *Unable to cast object of type 'System.Guid' to type 'System.String'* | `1d00f663-1111-2222-3333-444455556666` | same |
| `ToString(Guid)` over an upper-case value | `1d00f663-aaaa-...` | unchanged | same |
| `NameFromGuid` | `1d00f663_1111_...` | `Object_1d00f663_1111_...` | same |
| `G = Guid(S)`, `G = Guid.AsString(S)`, `G = Guid.WriteValue(G, S)` | 1 row each | unchanged | same |

Two supporting measurements, both on the same server: `FORMAT(<money>, 'C', 'en-US')` answers `$98.60`, `($1.00)`, `$1,000.50` and `$0.13`; and `Convert(varchar(36), Lower(<uniqueidentifier>))` answers lower case where the bare column answers upper (`1D00F663-…`), which is why the `Lower()` is needed here and is deliberately absent on the PostgreSQL device, whose `uuid` output is always lower case.

## Tests

| test | what it verifies |
|---|---|
| `LiveDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns` (extended) | A `Money` and a `Boolean` column added to the table it writes, and a fourth row, so the case now covers nine maps over five column types. Every expectation is read from the engine at run time. The four amounts are a negative one, one over a thousand, one that has to round and an ordinary one; both truth values appear. |
| `LiveDeviceTest.EveryGuidMapAnswersWhatTheEngineAnswers` (new) | All six maps this device registers over a D4 `Guid`: the three that render one as text, against the text the engine renders, and the three that make one from text, each through a restriction against the `Guid` column, against the same restriction over a table literal. Five values including one written in upper case, an all-zero one and one with the high bit set. |
| `LivePGSQLDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns` (extended) | A `Boolean` column added for the half of the shared class change that reaches that device. |
| `DeviceTranslationGoldenTests`, case `Query.Extend.Time` | `ToString(Flag) TB` added, so both devices' goldens now pin that the Boolean rendering really is pushed into the server. Without it a device that quietly left a rendering to the engine would pass the live case against itself - the pair is the guard, not either half. |
| `tests/goldens/devices/MSSQL/Query.Extend.Guid.sql` | Regenerated: the `RV` and `NG` columns are the corrected SQL. |
| `tests/goldens/devices/MSSQL/Query.Extend.Time.sql`, `tests/goldens/devices/PGSQL/Query.Extend.Time.sql` | Regenerated: `TM` is the `FORMAT` call, and `TB` is new on both. |

No test was added for a `ReadAsString` over a `Boolean`: neither device maps it, so the engine answers both sides and a case over it would record a pass that says nothing about the device. The rendering loops say so at the site.

`tests/DAE.Server.Tests/DeviceMapComparison.cs` is new, and is the one shared probe both live fixtures' comparison cases now use - evaluate the question over a device table, evaluate it over a literal, record a line if the two differ, record the device's own error rather than letting it end the case. It replaces the private copy in `LivePGSQLDeviceTest` and settles the `NOTE:` that fixture carried, which named this ticket's Money arm as the moment to pay for the duplication. The loops around it are still one per fixture, deliberately: the rows and column lists differ in what each server accepts and each device maps.

## Corpus: three checks start failing and one starts passing, all four correct

Measured 2026-12-12 against SQL Server 2016 LocalDB: **962 cases apply, 899 pass, 63 fail** (was 901/61). Check **227** (`Guid.ReadValue`) passes, its cast error being the defect this ticket fixed. Checks **717** (`NameFromGuid`), **988** (`ToString(Boolean)`) and **996** (`ToString(Money)`) now fail, each on its own recorded expectation: each records the text this device gave *before* the fix, and each contradicts what the engine answers. All three are recorded in `LiveDeviceTest.KnownFailureFamilies` against `tickets/blocked/device-corpus-expectations-the-engine-contradicts`, which owns the ruling. Of the 63, the families now name 43 and `bug-mssql-device-operator-coverage-failures` owns the other 20 - it was 40 and 21.

On PostgreSQL (16.2, local cluster): **936 apply, 770 pass, 166 fail**, families naming 144 and 22 left. Check 988 is the one that moved, and its pattern is added to `LivePGSQLDeviceTest.KnownFailureFamilies` too.

**One figure does not reconcile and the fixture says so rather than hiding it.** The PostgreSQL total was also 166 on 2026-12-11, with 143 patterned and 23 not. If 988 newly fails there, the earlier total should have been 165. Nothing between the two runs touched that device but this change, so by these two measurements one other check moved the other way in between; it was not chased. The failure *count* is deliberately not asserted by either fixture, for exactly this reason, so no test depends on which figure is right - but a reviewer re-measuring PostgreSQL may want to look at it, and that is the one number in this handoff not to take on trust.

## Documentation

- A migration-note entry for the four maps, naming the PostgreSQL device's `ToString(Boolean)` as moving with them.
- **The entry put `docs/migration-notes/devices-and-connections.md` eleven words over its 4,000-word cap, so the page was split**, which is what `tools/docs-migration-notes/README.md` prescribes for a page with no room. The four entries about what a D4 operator answers when the expression holding it is pushed into a SQL device - the current-time operators, the maps that render a value as text, the maps that count its characters, and this ticket's - moved to `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`. Parent 2,606 words, child 1,590. None of the four rows held a link, so nothing was rewritten and no `pages.tsv` key changed; the three moved lines and the new one are in `pages.tsv`, and both indexes and that README's split record are updated. **The subject boundary and the page name are a judgement call and are the thing to argue with if anything here is wrong.**
- `AGENTS.md`'s two corpus figures were stale and are re-measured: the SQL Server one said 254 failures and described a cascade that `bug-a-failed-device-query-breaks-the-next-statement` ended, and its "(3 cases)" for this fixture's non-corpus cases is now the seven it actually has.
- No architecture page and no plan section names any of the four maps, so neither was touched.

## Checks run

`dotnet build Dataphor.slnx` green. Then, with `DATAPHOR_TEST_MSSQL` pointed at `(localdb)\MSSQLLocalDB` and `DATAPHOR_TEST_PGSQL` at a local PostgreSQL 16.2 cluster:

- `--filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests"` - 38 tests, 36 passed, 2 "skipped" (the two corpus cases, which report their roll-up as a warning). 3.9 minutes.
- After a later simplification of the two rendering loops: `--filter "Name=EveryRenderingMapReturnsTheTextTheEngineReturns|Name=EveryGuidMapAnswersWhatTheEngineAnswers|Name=EveryCharacterCountingMapReturnsWhatTheEngineReturns|Name=TheDeviceComparesTextIgnoringCase|FullyQualifiedName~DeviceTranslationGoldenTests"` - 20 tests, all passed. The corpus cases were not re-run after that change, which touches no device code.
- `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py`, `python -m unittest discover -s tools/docs-migration-notes`, `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - all clean.

No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

## Gaps and things to look at

- **A fifth map of the same family is filed rather than fixed.** `System.ToString(System.Decimal)` renders the column's full stored scale on **both** SQL devices - `1.00000000` where the engine's `DecimalToStringNode` answers `1` - measured on both servers on 2026-12-12. It is out of this ticket's four, reaches both devices and is its own compatibility surface, so it went to `tickets/fix/bug-sql-devices-render-a-decimal-with-trailing-zeros` with the measurements, the shape constraints and the trap a trailing-zero trim has at scale 0. Corpus check 994 passes today against the wrong answer, which is the same situation as 996.
- **`FORMAT` is used for the Money map while the twelve date arms beside it stay hand-built.** The asymmetry is deliberate and is explained at both sites - the date maps were built that way before the version floor was settled - but a reviewer may reasonably think the date arms should collapse to three `FORMAT` calls now. That would be its own ticket; nothing here depends on it.
- **The en-US culture is hard-coded in the new Money map,** as it is in the date maps, while the engine renders in the process culture. The two agree only while that is the culture, and the comment says so. This is the existing precedent rather than a new decision.
- The `Money` ToString/ReadAsString pair now differs on purpose and carries a comment at each half saying why, mirroring the PostgreSQL device. A later reader "tidying" the pair into agreement is the failure those comments exist to stop; check they are legible enough to do that.
- The live fixtures only run where the two environment variables are set. CI's SQL Server is LocalDB 2019 or older, so the `FORMAT` call is proved against 2016 and 2019 and against nothing newer - the standing situation for every SQL Server pass in this suite, recorded in `AGENTS.md`.
