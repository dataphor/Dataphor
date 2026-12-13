description: For a long piece of text held in a SQL Server database, asking Dataphor where one piece of text occurs inside another gives a false answer when the text being looked for contains an underscore, a percent sign or a square bracket - those characters are treated as "match anything" instead of as themselves.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs
difficulty: easy
repro: static
severity: wrong-result
likelihood: normal-use
tradeoffs: It only affects the device's unbounded text type, not an ordinary text column, and only a pattern containing one of three characters - so a deployment that searches text columns for plain words never meets it; and the straightforward fix replaces a function that can use a full-text-style scan with one that cannot, which nobody has measured on a real workload.
----
## The two maps, and what they do with the pattern

`libraries/MSSQLDevice/Source/SystemCatalog.d4` lines 695 and 696 translate the two operators that ask where one piece of text occurs inside the device's **unbounded text** type (`SQLDevice.SQLText`, which this device declares as an `ntext` column):

```
SQLDevice.Pos(System.String, SQLDevice.SQLText)
  PatIndex('%' + {{0}} + '%', {{1}}) - 1
SQLDevice.IndexOf(SQLDevice.SQLText, System.String)
  PatIndex('%' + {{1}} + '%', {{0}}) - 1
```

`PATINDEX` takes a **pattern**, not a piece of text: inside it `%` means "any run of characters", `_` means "any one character", and `[`…`]` means "any one of these". The caller's text is dropped into that pattern unescaped, so a search for anything containing one of those characters searches for something else. The engine does a plain substring search - `StringUtility.IndexOf` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs`, which is `String.IndexOf` - and answers `-1` where there is no literal occurrence.

Measured 2026-12-12 on SQL Server 2016 LocalDB, running the generated expression itself against an `ntext` column holding `orderXid here`:

| the pattern asked for | the map answers | the engine answers |
|---|---|---|
| `order_id` | `0` | `-1` |
| `%` | `0` | `-1` |
| `[o]rder` | `0` | `-1` |
| `here` | `9` | `9` |

So a plain word is found correctly and anything carrying one of the three characters gives a false match at position 0. An underscore inside a searched-for name is ordinary in an application's data, which is why this is filed as normal use rather than contrived.

This is the SQL Server device only. The PostgreSQL device's two maps for the same operators (`libraries/PGSQLDevice/Source/SystemCatalog.d4` lines 745 and 746) use `position({{0}} in {{1}})`, which is a substring search and takes no pattern, so nothing there needs changing.

## What this is not

**Not the empty-pattern question.** `PATINDEX('%%', …)` answers 1, so these two maps also answer `0` for an empty pattern where the engine answers `-1` - which is the ruling `tickets/blocked/device-corpus-expectations-the-engine-contradicts` asks for, recorded there as an arm with the `System.String` maps' version of the same thing. Whatever is done here should leave the empty pattern answering what it answers today and let that ruling move it.

**Not about counting bytes.** `bug-mssql-device-counts-bytes-where-d4-counts-characters` went through this device's character-counting maps and corrected nine of them; these two count nothing. They were read in the same pass and left, because a wildcard pattern is a different defect with a different fix.

## What a fix has to decide

`CHARINDEX` is the literal-search counterpart and is what the device's `System.String` maps already use (through `MSSQLPos` and `MSSQLIndexOf`), so the obvious shape is `CharIndex({{0}}, {{1}}) - 1`. Two things to settle while doing it, neither of them obvious from the file:

- **`CHARINDEX` over an `ntext` column.** T-SQL's string functions mostly refuse `ntext` outright; the character-count work above had to `cast(… as nvarchar(max))` for exactly that reason. Measure whether `CHARINDEX` needs the same cast here, and what the cast costs on a column holding long values.
- **Escaping instead.** The alternative is to keep `PATINDEX` and escape `%`, `_` and `[` in the caller's text. That keeps whatever `PATINDEX` can do that `CHARINDEX` cannot, at the price of an escaping expression inside a translation string that cannot be factored out. Worth weighing only if the measurement above says the literal search is materially slower.

## The test it owes

A reproduction of the false match. The lowest layer that shows it is a live case over a table holding one of these columns, beside the engine's answer for the same values - the pattern this device's `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` already follows, reading every expectation from the engine at run time so the case needs no ruling about any recorded expectation. Note the shape constraint that case ran into: a row extractor over a table holding an unbounded text column is a plan no SQL device supports, so the expression has to appear somewhere the device *can* translate - a restriction over the table, for instance - rather than as an extended column read back row by row. A golden case in `DeviceTranslationGoldenTests` cannot stand in for it on its own: the corpus there is shared with the PostgreSQL device, which maps these two operators differently, so the golden would pin the generated SQL without saying whether the answer is right.
