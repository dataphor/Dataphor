description: For a long piece of text held in a SQL Server database, asking Dataphor where one piece of text occurs inside another gives a false answer when the text being looked for contains an underscore, a percent sign or a square bracket - those characters are treated as "match anything" instead of as themselves.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL, tests/goldens/devices/PGSQL, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
difficulty: easy
repro: verified
----
## The two maps, and what they do with the pattern

`libraries/MSSQLDevice/Source/SystemCatalog.d4` lines 832 and 833 translate the two operators that ask where one piece of text occurs inside the device's **unbounded text** type (`SQLDevice.SQLText`, which this device declares as an `ntext` column):

```
SQLDevice.Pos(System.String, SQLDevice.SQLText)
  PatIndex('%' + {{0}} + '%', {{1}}) - 1
SQLDevice.IndexOf(SQLDevice.SQLText, System.String)
  PatIndex('%' + {{1}} + '%', {{0}}) - 1
```

`PATINDEX` takes a **pattern**, not a piece of text: inside it `%` means "any run of characters", `_` means "any one character", and `[`…`]` means "any one of these". The caller's text is dropped into that pattern unescaped, so a search for anything containing one of those characters searches for something else. The engine does a plain substring search - `StringPosNode` and `StringIndexOfNode` over `StringUtility.IndexOf` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs`, which is `String.IndexOf` - and answers `-1` where there is no literal occurrence.

## Verified, end to end through the engine

The fix stage reproduced this through a running server rather than inferring it, on SQL Server 2016 LocalDB with an `ntext` column holding `orderXid here`. A table `P { ID : Integer, Note : SQLDevice.SQLText, key { ID } }` was created in an `MSSQLDevice`, and for each pattern the device's answer (`ScriptData('P add { Pos(''<pattern>'', Note) R } over { R }')`, which the device pushes into the server) was read beside the engine's answer for the same pattern over the same value written as a literal, which a literal makes the engine evaluate:

| the pattern asked for | the device answers | the engine answers |
|---|---|---|
| `order_id` | `0` | `-1` |
| `%` | `0` | `-1` |
| `[o]rder` | `0` | `-1` |
| `here` | `9` | `9` |
| `` (empty) | `0` | `-1` |

`IndexOf` answered exactly as `Pos` did on every row. So a plain word is found correctly and anything carrying one of the three characters gives a false match at position 0.

This is the SQL Server device only. The PostgreSQL device's two maps for the same operators (`libraries/PGSQLDevice/Source/SystemCatalog.d4` lines 745 and 746) use `position({{0}} in {{1}})`, which is a substring search and takes no pattern, so nothing there needs changing.

## What to write, and why each piece of it is there

The fix stage measured the three candidate expressions against the same `ntext` value. Use:

```
SQLDevice.Pos(System.String, SQLDevice.SQLText)
  (case when DataLength({{0}}) = 0 then 1 else CharIndex({{0}}, cast({{1}} as nvarchar(max))) end - 1)
SQLDevice.IndexOf(SQLDevice.SQLText, System.String)
  (case when DataLength({{1}}) = 0 then 1 else CharIndex({{1}}, cast({{0}} as nvarchar(max))) end - 1)
```

Three things in that expression are load-bearing, each one measured:

- **`CHARINDEX` rather than `PATINDEX`.** It is a literal search and takes no pattern, and it is what this device's `System.String` maps already use, through `MSSQLPos` and `MSSQLIndexOf` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs`. Measured: it answers `-1` for `order_id`, `%` and `[o]rder` and `9` for `here` - the engine's answers.
- **The cast to `nvarchar(max)` is required, and silence is what it buys.** `CHARINDEX` does accept an `ntext` argument, but SQL Server converts it to `nvarchar(4000)` first and says nothing. Measured on a 5,006-character value whose needle starts at character 5,001: `CharIndex('needle', v)` answered `0` - not found - and `CharIndex('needle', cast(v as nvarchar(max)))` answered `5001`. `PATINDEX` needs no cast and answered `5001` on the same value, so without the cast this fix would trade a wrong answer for long patterns for a wrong answer on long values. This is the same reason `SQLDevice.Length(SQLDevice.SQLText)` and `SQLDevice.SQLText.ReadValue` on lines 822 and 828 carry the same cast; keep the three spellings identical.
- **The empty-pattern arm keeps today's answer.** `CharIndex('', x)` is `0`, so without the arm these maps would answer `-1` for an empty pattern where they answer `0` today. Which of the two is the specification is the ruling `tickets/blocked/device-corpus-expectations-the-engine-contradicts` asks for - the engine's `-1` is deliberate and the device-coverage corpus's check 722 records `0` - so this fix leaves it where it is and lets that ruling move it. Test the pattern with `DataLength(...) = 0` and not with `= ''`: T-SQL compares character strings blank-padded, so a pattern of nothing but blanks compares equal to `''`, which is the defect `MSSQLPos`'s own comment records. Measured: with this arm, a pattern of one blank answers `8` over `orderXid here`, which is the engine's answer, and an empty pattern answers `0` as it does today.

A `case` expression inside a `Storage.TranslationString` is an established shape in this file - `System.CompareText(System.String, System.String)` on line 816 carries one - so nothing new is needed to make the braces and the nesting work. Keep the outer parentheses: the arithmetic ends up embedded in a larger expression.

**The cast's cost, which the fix ticket asked for and nobody had measured.** On a table of 2,000 rows of 20,006-character `ntext` values with the needle at the end - the worst case for both, since both scan the whole value - `PATINDEX` took 6,857 ms and 6,930 ms over two runs and `CHARINDEX` over the cast took 7,461 ms and 7,066 ms. That is within a few per cent, so the literal search is not materially slower and the alternative in the fix ticket - keeping `PATINDEX` and escaping `%`, `_` and `[` inside the translation string - is not worth its complexity. Don't take it.

## Escaping is not the route

Recorded so the next reader does not re-weigh it: escaping three characters inside a translation string means three nested `REPLACE` calls around the caller's pattern, written out twice because a translation string is catalog data and cannot be factored out, and it would still leave `PATINDEX`'s own empty-pattern answer in place. The measurement above removes its only argument.

## The test it owes

A reproduction of the false match, in `tests/DAE.Server.Tests/LiveDeviceTest.cs` beside `EveryCharacterCountingMapReturnsWhatTheEngineReturns`, which is the pattern to follow: it reads every expectation from the engine at run time by applying the same operator to the same value written as a literal, so the case needs no ruling about any recorded expectation and is not a second oracle beside the corpus. There is **no** device-coverage check over `Pos(System.String, SQLDevice.SQLText)` or `IndexOf(SQLDevice.SQLText, System.String)` - the corpus's `Pos` and `IndexOf` checks are over `System.String` and `System.IString` only - so no recorded expectation is at risk here.

Two shape facts the fix stage measured, so the implement stage does not rediscover them:

- **The row-extractor shape the character-counting case uses does not work over a table holding an `SQLText` column.** `(P add { … })[1 by { ID }]` makes the device report *Plan is not supported because the device does not support equality comparison for values of type "SQLDevice.SQLText"*, and the plan then splits, with the restriction left to the engine.
- **An extended column with a projection does work and is pushed into the server:** `P add { Pos('<pattern>', Note) R } over { R }` - the projection drops the `SQLText` column, so nothing asks the device for a plan it refuses. That this expression gives the device's wrong answer today and the engine's answer for the same literal is itself the evidence it is pushed down.

Add a corpus case to `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` beside `Query.Extend.TextRead` (line 588) over the existing `TextColumn` table, for instance `TextColumn add { Pos("x_y", Note) P, IndexOf(Note, "x_y") I }`. It cannot say whether the answer is right - the corpus is shared with the PostgreSQL device, which maps these two operators differently - but it pins that the device really does push both of them into the server, which is what stops the live case passing against itself once the two sides agree. This is the same pairing the character-counting case and `Query.Extend.Guid` already rely on; say so in the case's remarks. Regenerate both devices' goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read the two files before committing them.

## Migration note

The answer an application gets back changes, so this needs an entry in `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`, whose existing byte-count entry already carries `IndexOf(` and `Pos(` in its `Look for` cell and already explains the catalog-rebuild caveat (a device's operator maps are catalog data written when the device is first registered, so a catalog built before the change keeps the old maps). Refer to that rather than repeating it: the page is at 3,473 words of a 4,000-word cap, so write the new entry tersely - about 250 words. `Look for` should name `Pos(` and `IndexOf(` beside a column of an unbounded text type, and the characters `_`, `%` and `[` inside the pattern.

## Neighbour in the same file

`tickets/fix/bug-a-device-text-position-outside-the-value-answers-wrongly` edits different maps in the same `SystemCatalog.d4` - the `Insert` and `SubString` position clamping, not these two - so expect an overlapping edit in the file but not in the lines. Line numbers in this ticket were read on 2026-12-13; they moved once already, when `bug-mssql-device-counts-bytes-where-d4-counts-characters` added comments above them, so grep for `PatIndex` rather than trusting them.

## TODO

- Replace the two `Storage.TranslationString` values on lines 832 and 833 of `libraries/MSSQLDevice/Source/SystemCatalog.d4` with the `case`/`CharIndex`/`cast` expressions above. Preserve the file's tabs, CRLF line endings and byte-order-mark state.
- Add a comment above the pair, in the style of the maps around them: what `PATINDEX` did to a pattern carrying `_`, `%` or `[`, the measured table, why the cast is there, and why the empty-pattern arm keeps today's answer and points at `device-corpus-expectations-the-engine-contradicts`.
- Add the live reproduction to `tests/DAE.Server.Tests/LiveDeviceTest.cs`, reading every expectation from the engine, using the extended-column-with-projection shape, over at least the five patterns in the table above. Guard it on `TestEnvironment.MSSQLConfigured` and drop the table in a `finally`, as the neighbouring cases do.
- Add the `Query.Extend` corpus case to `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` and regenerate both devices' goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1`.
- Add the migration-notes entry, then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: `--filter` over `LiveDeviceTest`, `MSSQLDeviceTranslationGoldenTests` and `PGSQLDeviceTranslationGoldenTests`. Name the filters in the handoff. The live fixture needs `DATAPHOR_TEST_MSSQL` set to a server (for example `Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI`) and `sqllocaldb start MSSQLLocalDB`; without it the case ignores itself and the reproduction is unproven, so say in the handoff whether it actually ran.
