description: For a long piece of text held in a SQL Server database, asking Dataphor where one piece of text occurs inside another gave a false answer when the text being looked for contained an underscore, a percent sign or a square bracket - those characters were treated as "match anything" instead of as themselves. The two translations now search for the text literally.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/TestServerInstance.cs, tests/goldens/devices/MSSQL/Query.Extend.TextSearch.sql, tests/goldens/devices/PGSQL/Query.Extend.TextSearch.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
repro: verified
----
## What landed

`SQLDevice.Pos(System.String, SQLDevice.SQLText)` and `SQLDevice.IndexOf(SQLDevice.SQLText, System.String)` in `libraries/MSSQLDevice/Source/SystemCatalog.d4` - the operators that ask where one piece of text occurs inside the SQL Server device's unbounded text type, which the device declares as an `ntext` column - were translated with T-SQL's `PATINDEX`, which takes a *pattern*. The caller's text went into that pattern unescaped, so `%`, `_` and `[`...`]` inside it meant "match anything" rather than themselves, and a search carrying one of them reported a match at the start of the value where the engine answers "not found".

They are a literal `CHARINDEX` over a cast to `nvarchar(max)` now, with one arm for an empty pattern that keeps the answer `PATINDEX` gave:

```
(case when DataLength({{0}}) = 0 and {{1}} is not null then 1 else CharIndex({{0}}, cast({{1}} as nvarchar(max))) end - 1)
(case when DataLength({{1}}) = 0 and {{0}} is not null then 1 else CharIndex({{1}}, cast({{0}} as nvarchar(max))) end - 1)
```

The implement stage, `ticket(implement): bug-mssql-device-text-search-matches-wildcards`, wrote everything above except the `is not null` guard in each arm, which this review added - see the first finding below. A comment above the pair records what `PATINDEX` did, why the cast is there, why the empty-pattern arm neither changes nor decides today's answer, why the arm needs that guard, and why escaping was weighed and not taken, each with its measurement.

Also landed: the reproduction in `LiveDeviceTest`, a golden corpus case with both devices' goldens, the migration-notes entry with its `pages.tsv` line, and a re-measured case count in `AGENTS.md`.

## What a reader of this ticket should know about the behaviour

- **A search inside an unbounded text column on a SQL Server device now finds the text asked for.** Over a column holding `orderXid here`, each of `order_id`, `_`, `%` and `[o]rder` answered `0` before and answers `-1` now, which is what the engine answers; `here` answered `9` before and after. The same search over a `String` column was never affected - those maps were already a literal `CHARINDEX`.
- **The cast to `nvarchar(max)` is load-bearing.** `CHARINDEX` accepts an `ntext` argument but SQL Server converts it to `nvarchar(4000)` first and says nothing, so without the cast the fix would have traded wrong answers for wildcard patterns for wrong answers on every value longer than 4,000 characters.
- **An empty search pattern still answers `0`, and that is deliberately not settled here.** Whether `0` or the engine's `-1` is the specification is the open ruling `tickets/blocked/device-corpus-expectations-the-engine-contradicts` asks for. What this ticket did settle is that the answer is nil when the value is nil, whichever way that ruling goes.
- **Only the SQL Server device changed.** The PostgreSQL device translates these two with `position(... in ...)`, already a literal search with no empty-pattern arm and so no nil hole; its golden file is new only because the golden corpus is shared between the two devices.
- **An existing catalog keeps the old maps.** Operator maps are catalog data written when the device is registered, so the corrected translations arrive with a catalog rebuild or a re-created device. The migration-notes entry says so and points at the character-counting entry above it for the route.

## Review findings

The implement diff was read before its handoff summary. Everything below was found by reading and running the code; the measurements are this stage's own except where it says otherwise.

### Fixed in this pass

**1. The empty-pattern arm did not propagate nil, which was a regression the implement stage introduced.** `case when DataLength(<pattern>) = 0 then 1 ... end - 1` reads the pattern only, so an empty pattern answered `0` whatever the value was - including when the value was nil. Measured 2026-12-13 on SQL Server 2016 LocalDB, the three forms side by side over an `ntext` column holding a nil: the old `PATINDEX` map answered nil, the committed `CharIndex` map answered `0`, and the arm with `and <the value> is not null` added answers nil again, with every other answer of both maps - the single-blank pattern that the `DataLength` test exists for included - unchanged. The engine's own implementations of these two signatures answer nil as well (`SQLDevice.Pos` and `SQLDevice.IndexOf` are declared over `System.StringPosNode` and `System.StringIndexOfNode` in `libraries/SQLDevice/Documents/Register.d4`, and both return null if either argument is null), and so does the PostgreSQL device. So the committed arm did not do what its own comment said it did - keep the answer `PATINDEX` gave - and the guard is what makes that sentence true. The guard is in both maps, the MSSQL golden was regenerated for it, and row 3 of the live case is its reproduction: with the guard removed and the solution rebuilt, that case reports exactly two disagreements, `SQLDevice.Pos("", Note)` and `SQLDevice.IndexOf(Note, "")` over the nil row, each `0` against the engine's nil, and nothing else moves.

**2. The golden corpus case named the operators unqualified, where its own neighbour qualifies them.** The handoff's open question - "whether the golden case should also be spelled with the qualified names" - was argued there from "that is how every other case in that corpus is written", which is not so: the case immediately above it, `Query.Extend.TextRead`, already writes `SQLDevice.Length(Note)`. The case is `SQLDevice.Pos`/`SQLDevice.IndexOf` now, so the golden corpus and the live fixture ask for the same two signatures by name rather than one of them relying on the golden library's requisites. This also answered the question behind it: regenerating produced byte-identical SQL for **both** devices, which is positive evidence that the unqualified spelling really was reaching the `SQLDevice` maps and not the `String` ones.

**3. `TestServerInstance.Evaluate` could not express a nil answer, which is why the reproduction needed one line of harness.** Its body returned `IDataValue.AsNative`, which raises *A nil was encountered where a value was expected* - so a case comparing answers that may legitimately be nil could not be written at all. It takes an optional `allowNil` now, defaulting to the old behaviour, so none of the other 133 call sites changes and the compiler guarantees the old path for them: `allowNil && value.IsNil ? null : value.AsNative` is exactly `value.AsNative` when the flag is false.

**4. `AGENTS.md` quoted a translation-case count the implement stage made stale.** Its device-goldens paragraph said "a corpus of 42 cases (measured 2026-12-12)" and the new case made it 43 - re-measured with the command the paragraph itself names, plus the golden-update run's own "wrote 43 golden file(s)" and the file counts of both golden folders. The figure and its date are corrected. No other tracked file quotes it.

### Parked on an existing ticket, not filed as a new one

**The same unguarded arm is in the C# `MSSQLPos` and `MSSQLIndexOf`, over a `System.String` column.** `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs` builds the same `case when DataLength(<pattern>) = 0 then 1 else CharIndex(...) end - 1`, so an empty pattern over a nil `String` column answers `0` there too. That is long-standing rather than new - the `<pattern> = ''` test it replaced on 12 December answered `0` for a nil value as well - and it is real rather than conditional, so it is not a tripwire.

It is **not** a new ticket, and it is deliberately not fixed here, because the arm exists only until the ruling above is made: answer the engine's `-1` and the arm is deleted, `CHARINDEX` propagates nil by itself and there is nothing left to guard; answer the corpus's `0` and the arm stays and needs the same guard. Either way the work lands with that ruling, and fixing it beforehand would owe the migration notes an entry about an answer the ruling may move again. So it is recorded as an arm of `tickets/blocked/device-corpus-expectations-the-engine-contradicts` - which already owns check 722 and already carries a `NOTE:` at that code site - and the `NOTE:` there gained the nil hole, the exact guard that closes it, and the reason it waits. No corpus check is at stake either way: check 722's row is an empty pattern over an *empty* value, and no check of either corpus asserts these operators over a nil.

### Checked and found sound - nothing to do

- **The two translation strings against the implement ticket's text, character for character.** They match, and the three `nvarchar(max)` spellings in the file (`SQLDevice.SQLText.ReadValue`, `SQLDevice.Length`, these two) are identical, which the comment asks a future editor to keep.
- **The cast's necessity was re-measured rather than inherited**, as the handoff said it had been: taking it out and rebuilding fails row 2 of the live case, the device answering `-1` where the engine answers `5000` for a needle at character 5,001 of a 5,006-character value.
- **The migration-notes entry needs no change, and the fix is what makes that true.** Its sentence "an empty pattern still answers `0` as it did; nothing else about the two operators changes" was false as committed - an empty pattern over a nil value answered `0` where it had answered nil - and is true with the guard. Nothing about nil is owed an entry, because against 3.1 nothing about nil changes: `PATINDEX` answered nil and these maps answer nil.
- **The entry's `Look for` cell.** `Pos(`, `IndexOf(` with a trailing open parenthesis is the convention of this very page (the `Decimal` entry above uses `ToString(`), it is not the empty-parenthesis form `tools/docs-migration-notes/README.md` warns against, and it is strictly better than the bare names, which also match identifiers like `Position`. The cell is honest that what distinguishes an affected call is the searched column's type, which no string can express. `check_notes.py` reports it clean.
- **The comment above the pair is long - 26 lines now - and is left long on purpose.** It carries five measured facts, each of which the implement ticket asked for or this review added, and its neighbours in the file (`System.Length`, `SQLDevice.SQLText.ReadValue`, `MSSQLPos`) carry comments of the same shape and scale. Nothing in it narrates a statement; every paragraph says something the code cannot. It was tightened while the nil paragraph went in, so it is one line longer than the committed version while saying one more thing.
- **Resource cleanup and error paths.** The live case drops its table in a `finally`, and the harness still stops its process and disconnects its session in `finally` blocks whether or not the value access raises.
- **Interactions.** Making the live case's column admit nil changes the device's `create table` for that one test table and nothing else; both existing rows still insert and both operators still answer the same over them. No other golden file moved when the set was regenerated - 43 written, 1 different.
- **Nothing was found in the two `SubString` maps, the `Length` map or the read accessor above the pair**, which the same cast reasoning covers and which this change does not touch.
- **Nothing is owed to `docs/modernization-plan/known-defects.md` or `docs/reference/libraries/MSSQLDevice.md`**: the first is the list of defects known at the start of the port, where no sibling device-map ticket is recorded either, and the second documents device *settings*, not operator maps.

### Empty categories, and why

- **No new ticket was filed.** The one major finding (the C# arm) resolves at a site an open ticket already owns, so it is an arm of that ticket rather than a new one, per the rule that the Nth instance of a class with a ticket is evidence.
- **No tripwire was recorded.** Nothing found here is conditional - the nil hole is wrong the moment its path runs, which is why it is a ticket arm and a fix rather than a `NOTE:` about a future condition. The `NOTE:` added at the C# site is the index of that arm, not a tripwire.
- **No accepted-tradeoff `NOTE:` at any site was re-opened.** The one in the area, on `MSSQLPos`, states the empty-pattern contradiction and names the ruling that revisits it; its revisit condition has not tripped, so nothing in it was re-litigated - the nil hole is a different fact about the same arm and was added beside it.
- **No test was cut.** The implement stage's two tests both pay for themselves under this project's rules: the live case is the reproduction of the bug at the lowest layer that shows it, and the golden case pins a contract (that both devices push both operators into the server) that nothing else verifies. One row was added to the first, for the defect this review found. No test restates the implementation or verifies a mock.

## Verification

Everything ran against SQL Server 2016 LocalDB (`Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI`, after `sqllocaldb start MSSQLLocalDB`), so the live case really ran rather than reporting green on an ignore. The build was run first every time and never left an error for CI.

```
dotnet build Dataphor.slnx                                     # 0 errors
DATAPHOR_UPDATE_DEVICE_GOLDENS=1 dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"
                                                               # wrote 43 goldens, deleted 0; one file differed
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' \
  dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"
                                                               # Passed: 26, Skipped: 1, Failed: 0
python tools/docs-migration-notes/check_notes.py      # 331 entries on 30 pages, 0 errors
python tools/docs-size-check/check_size.py            # 58 files checked, 0 over the limit
python tools/docs-link-check/check_links.py           # 4274 links checked, 0 errors
```

That is the review ring: the implement stage's targeted set together with the neighbouring live cases in the same fixture and both devices' translation goldens, run once. Two narrower runs followed it, for the fix this stage made rather than as a repeat of the whole: the guard-removed run of `EveryTextSearchOverAnUnboundedColumnReturnsWhatTheEngineReturns` alone, which failed with the two expected disagreements and nothing else, and a final `EveryTextSearchOverAnUnboundedColumnReturnsWhatTheEngineReturns|EveryCharacterCountingMapReturnsWhatTheEngineReturns|...GoldenTests` run, 18 passed. The part commands were not run: the change is one device's catalog text and the tests over it, not build or test infrastructure and not the lexer, parser or compiler.

The one skip is `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer`, which reports its roll-up as a warning by design and is unrelated to this change; its roll-up cannot move, because no check of either corpus covers an empty pattern over a nil. No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

One measurement is restated from the fix stage rather than re-measured: the relative cost of `CHARINDEX`-over-cast against `PATINDEX` on 2,000 rows of 20,006-character values, which the comment carries as the reason escaping was not taken. The cast's necessity, the wildcard table and the nil behaviour are all this stage's own measurements.
