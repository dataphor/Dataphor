description: For a long piece of text held in a SQL Server database, asking Dataphor where one piece of text occurs inside another gave a false answer when the text being looked for contained an underscore, a percent sign or a square bracket - those characters were treated as "match anything" instead of as themselves. The two translations now search for the text literally.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.TextSearch.sql, tests/goldens/devices/PGSQL/Query.Extend.TextSearch.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What changed

The two `Storage.TranslationString` values in `libraries/MSSQLDevice/Source/SystemCatalog.d4` for `SQLDevice.Pos(System.String, SQLDevice.SQLText)` and `SQLDevice.IndexOf(SQLDevice.SQLText, System.String)` - the operators that ask where one piece of text occurs inside the device's unbounded text type, which this device declares as an `ntext` column - were `PatIndex('%' + <pattern> + '%', <value>)`. `PATINDEX` takes a pattern, so `%`, `_` and `[`…`]` in the caller's text meant "match anything" rather than themselves. They are now, exactly as the implement ticket specified:

```
(case when DataLength({{0}}) = 0 then 1 else CharIndex({{0}}, cast({{1}} as nvarchar(max))) end - 1)
(case when DataLength({{1}}) = 0 then 1 else CharIndex({{1}}, cast({{0}} as nvarchar(max))) end - 1)
```

A comment above the pair records what `PATINDEX` did, the measured table, why the cast is there, why the empty-pattern arm keeps today's answer and points at `tickets/blocked/device-corpus-expectations-the-engine-contradicts`, and why escaping was not taken.

Also added: the live reproduction, a golden corpus case with both devices' regenerated goldens, and the migration-notes entry with its `pages.tsv` line.

## One thing the implement ticket did not know, and it changes how the case is written

**Which operator a D4 `Pos` over an unbounded text column resolves to depends on what the session's current library requires, and the unqualified spelling does not reach the maps this ticket is about.** Measured 2026-12-13 with `ShowPlan` over a live table on `TestFramework.Coverage.Base.TestDevice`: `Pos("order_id", Note)` where `Note` is a `SQLDevice.SQLText` column compiles to `.System.Pos('order_id', .SQLDevice.SQLText.ReadValue(.Note))` - the `String` signature over the read accessor, after the narrowing conversion `SQLDevice`'s `Register.d4` declares - because `SQLDevice` is not in that session's name scope. The device then translates the `String` maps (`MSSQLPos`, which was already a literal `CharIndex`) over the cast the read accessor carries, and answers correctly. So the first draft of the live case passed identically before and after the fix: it was measuring maps that were never wrong.

The case names `SQLDevice.Pos` and `SQLDevice.IndexOf` explicitly, and then it reproduces. The golden corpus's own library does require `SQLDevice`, which is why its unqualified `Pos`/`IndexOf` case records the `SQLDevice` maps' SQL rather than the `String` ones - that asymmetry between the two test files is deliberate and the remark on `TextSearchExpressions` states it. **Worth a reviewer's eye:** whether the golden case should also be spelled with the qualified names, so that the two files cannot drift apart silently if the golden corpus's library requisites ever change. It was left unqualified because that is how every other case in that corpus is written.

## What was verified, and how

Everything below ran against SQL Server 2016 LocalDB (`Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI`, after `sqllocaldb start MSSQLLocalDB`), so the live case really ran and is not reported green on an ignore.

- **The reproduction fails before the fix.** With the two maps put back to `PatIndex` and the whole solution rebuilt (the catalog is an embedded resource of `AlphoraMSSQLDevice.dll`, so rebuilding only the test project proves nothing - that cost one wasted cycle here), the new case reports eight disagreements: `SQLDevice.Pos` and `SQLDevice.IndexOf` each answering `0` where the engine answers `-1`, for each of `order_id`, `_`, `%` and `[o]rder`. That is the implement ticket's measured table, plus the bare underscore. `here`, a single blank and the long value agreed before the fix as well as after.
- **The cast to `nvarchar(max)` is load-bearing, re-measured here rather than inherited.** With the cast taken out of both maps and the solution rebuilt, row 2 of the case fails: the device answers `-1` where the engine answers `5000`, for the needle starting at character 5,001 of a 5,006-character value. With the cast, it agrees. So the second row of the case is the guard for the cast and not decoration.
- **Both devices do push both operators into the server.** The regenerated goldens say so: `tests/goldens/devices/MSSQL/Query.Extend.TextSearch.sql` carries the two `case when DataLength('x_y') = 0 …` expressions and `tests/goldens/devices/PGSQL/Query.Extend.TextSearch.sql` carries `position('x_y' in "T1"."Note") - 1`. Both files were read before being committed. No other golden file changed.
- **The perf numbers and the 5,006-character `PATINDEX` figure in the new comment are the fix stage's measurements, restated, not re-measured here.** The cast's necessity was re-measured (above); the *relative cost* of `CHARINDEX`-over-cast against `PATINDEX` on 2,000 rows of 20,006-character values was not.

### Tests added

| Test | What it verifies |
|---|---|
| `LiveDeviceTest.EveryTextSearchOverAnUnboundedColumnReturnsWhatTheEngineReturns` | That `SQLDevice.Pos` and `SQLDevice.IndexOf` pushed into a real SQL Server answer what the engine answers for the same pattern and value, over six patterns on `orderXid here` (`order_id`, `_`, `%`, `[o]rder`, `here`, a single blank) and one 5,006-character value with the needle past character 4,000. Every expectation is read from the engine at run time by applying the same operator to the same value written as a literal, so the case is not a second oracle beside the device-coverage corpus. The empty pattern is deliberately left out: the two answer `0` for it here and `-1` in the engine, and which is the specification is what `tickets/blocked/device-corpus-expectations-the-engine-contradicts` asks - the same omission `CharacterCountExpressions` already makes. |
| `DeviceTranslationGoldenTests` case `Query.Extend.TextSearch` | That both devices really do translate both operators rather than leaving either to the engine. It cannot say the answer is right - the corpus is shared with the PostgreSQL device, which maps these two differently - which is why it is the pair with the live case that guards this, as for `Query.Extend.Guid`. |

### Commands run

```
dotnet build Dataphor.slnx                                     # 0 errors
DATAPHOR_UPDATE_DEVICE_GOLDENS=1 dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' \
  dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"
# Passed: 26, Skipped: 1, Failed: 0
python tools/docs-migration-notes/check_notes.py      # 331 entries on 30 pages, 0 errors
python tools/docs-size-check/check_size.py            # 58 files checked, 0 over the limit
python tools/docs-link-check/check_links.py           # 4274 links checked, 0 errors
```

The one skip is `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer`, which reports its roll-up as a warning by design and is unrelated to this change. No pre-existing failure surfaced.

## Known gaps, for the reviewer

- **The empty-pattern answer is unchanged by design and so is untested.** The arm exists to keep today's `0`, and no test asserts it either way, because asserting it would decide the open ruling. A reviewer who thinks that arm deserves a pin should take it up with that ticket rather than here.
- **Only the SQL Server device changed.** The PostgreSQL device's `position(... in ...)` is a literal search and needs nothing; its golden is new only because the corpus case is shared.
- **Nothing was done about operator-map staleness.** A catalog built before this change keeps the old maps; the migration-notes entry refers to the character-counting entry above it, which already explains the catalog-rebuild route, rather than repeating it.
- **The comment above the pair is long** - about twenty lines, carrying four measured facts. The file's neighbouring maps carry comments of the same kind, and the implement ticket asked for each of these facts, but a reviewer may reasonably want it tightened.

## Review focus

- The two translation strings against the implement ticket's text, character for character, and the three `nvarchar(max)` spellings in this file (`SQLDevice.SQLText.ReadValue`, `SQLDevice.Length`, these two) still being identical.
- Whether the golden case should name the qualified operators, per the question above.
- The migration-notes entry's `Look for` cell: it names `Pos(`, `IndexOf(` and the three characters, and says the thing that actually distinguishes an affected call is the column's type. Whether that is findable enough by `grep` is the judgment to check.
- Source hygiene: `SystemCatalog.d4` keeps CRLF and no byte-order mark; `LiveDeviceTest.cs` keeps its byte-order mark; the two new golden files are LF, as every other file in `tests/goldens/devices/` is.
