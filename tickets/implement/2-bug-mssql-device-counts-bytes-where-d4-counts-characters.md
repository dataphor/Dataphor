description: For a table held in a SQL Server database, Dataphor reports the length of a piece of text as twice what it is, pads text to the wrong width, and answers "does this text end with that text" wrongly - all because the translation counts bytes where the language counts characters.
prereq: bug-a-failed-device-query-breaks-the-next-statement
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/MSSQLDeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL
difficulty: medium
repro: verified
----
## One root cause, six operator maps

`libraries/MSSQLDevice/Source/SystemCatalog.d4` translates `System.Length(System.String)` into T-SQL's `DataLength`, with a comment at line 609 saying why: *"This uses DATALENGTH because the LEN operator in T-SQL excludes trailing blanks."* That was correct while a D4 `String` column was a `varchar`, one byte per character. It is not correct any more. `bug-mssql-device-text-columns-lose-characters` made `MSSQLDevice.MSSQLString` declare `nvarchar(n)`, two bytes per character, so **`DataLength` now returns twice the number of characters** - and five more maps are built on top of it.

Measured 2026-12-11 against SQL Server 2016 LocalDB, by writing rows into a table on the device and comparing each expression over that table with the same expression over the same values written as literals (so the right-hand column is the engine's own answer, not an assumption):

| expression | the device answers | the engine answers |
|---|---|---|
| `Length("Alphora")` | `14` | `7` |
| `Length("I am your father")` | `32` | `16` |
| `Length("A_B")` | `6` | `3` |
| `Length("")` | `0` | `0` |
| `PadLeft("Four", 10)` | `"  Four"` | `"      Four"` |
| `PadRight("Four", 10)` | `"Four  "` | `"Four      "` |
| `PadLeft("Four", 10, "x")` | `"xxFour"` | `"xxxxxxFour"` |
| `PadRight("Four", 10, "x")` | `"Fourxx"` | `"Fourxxxxxx"` |
| `EndsWith("Alphora", "ora")` | `false` | `true` |
| `EndsWith("Four", "Four")` | `true` | `true` |
| `EndsWith("", "")` | `false` | `true` |

The padding maps (lines 624-627) read `(select case when DataLength({{0}}) >= {{1}} then {{0}} else space({{1}} - DataLength({{0}})) + {{0}} end)`: they compare a character count the caller gave with a byte count the server gave, so `"Four"` padded to 10 gets `10 - 8 = 2` pad characters instead of 6. The `EndsWith` map (line 897) reads `case when (Len({{1}}) <> 0 and Charindex({{1}}, {{0}}) = DataLength({{0}} + '1') - DataLength({{1}} + '1') + 1) then 1 else 0 end`: `Charindex` returns a character position and the right-hand side is about twice one, so the two agree only when the strings are the same length - which is why `EndsWith` on this device is true exactly when the two strings are equal.

**The same operators over `System.IString` have the same defect and a different flavour of it.** Line 721 maps `System.Length(System.IString)` to `Len`, whose own comment admits *"This is not an exact mapping because the LEN operator in T-SQL excludes trailing blanks"*, and lines 736-739 pad `IString` with `DataLength` exactly as the `String` maps do. So the two spellings of `Length` on one device disagree with each other, and both disagree with the engine.

## The corpus checks this accounts for

Device-coverage checks, by `DeviceCase.ID` as the corpus holds it today (read `DeviceCase` for `ID`, `Name` and `Sequence` rather than the `/*<n>ID, */` comments, which have drifted):

| check | operator | recorded message |
|---|---|---|
| 614 | `Length(String)` | *System.Length(String) failed.* |
| 718, 719 | `PadLeft(String,Integer)`, `PadLeft(String,Integer,String)` | *System.PadLeft(…) failed.* |
| 720, 721 | `PadRight(String,Integer)`, `PadRight(String,Integer,String)` | *System.PadRight(…) failed.* |
| 198 | `EndsWith(String,String)` | *EndsWith(String,String) failed. Not Working Regardless of String Case.* - it expects `EndsWith("Dataphoria","ria")` to be true |
| 199 | `EndsWith(String,String)` | *EndsWith(String,String) failed. Not comparing Case Sensitively* - **half this ticket's**: it wants `EndsWith("Dataphoria","ria")` true, which this fixes, **and** `EndsWith("Dataphor","DATAPHOR")` false, which it will not, because `Charindex` answers with the column's collation. That half is `tickets/blocked/device-pushdown-comparison-and-order-semantics`', and 199 stays a known failure until that is ruled on. |

Checks 751 and 752 (`StartsWith`) are **not** this ticket's: they hold identical data and differ only in their message, and both turn on `StartsWith("Dataphor","DATAPHOR")` being false, which is the collation question. Measured both ways to be sure: on a database created `collate SQL_Latin1_General_CP1_CS_AS` the device's `StartsWith` agrees with the engine on every case-differing pair, and on the default `SQL_Latin1_General_CP1_CI_AS` it does not.

## Two defects at the same site that no corpus check covers

- **`StartsWith` refuses an empty prefix.** The map (line 896) is `case when (Len({{1}}) <> 0 and CharIndex({{1}}, {{0}}) = 1) then 1 else 0 end`, and that `Len({{1}}) <> 0` guard makes `StartsWith("", "")` false on the device where the engine answers true. Measured on both collations, so it is not the collation. Fix it with the rest: it is one clause on a line this ticket already edits. (The guard exists because `CharIndex('', x)` is 0 in T-SQL, not 1 - whatever replaces it has to keep answering true for an empty prefix.)
- **`IndexOf("", "")` is 0 on the device and -1 in the engine**, measured the same way. Which of the two is right is not obvious - .NET's own `"".IndexOf("")` is 0, so the engine may be the odd one here - and no corpus check covers it. Record it, decide whether it is the same root cause, and if it is not, leave a `NOTE:` at the map site saying what was measured rather than changing it.

## What a fix has to achieve

Every one of these maps needs **a character count, not a byte count**, and it has to stay right for a column a deployment has opted out of Unicode for (`Storage.DomainName` on the column, which `device-mssql-string-parameters` made the per-column escape hatch) - so `DataLength(x) / 2` is not the answer. The shape that is independent of both the column type and the collation is `Len(x + '.') - 1`: `Len` trims trailing blanks, and appending a character before measuring is what stops it. That is the same trick the existing `EndsWith` map already reaches for with `DataLength({{0}} + '1')`, applied to the operator that trims.

`EndsWith` is then simpler written as a suffix test than as a position arithmetic - `case when Right({{0}}, Len({{1}} + '.') - 1) = {{1}} then 1 else 0 end` answers true for an empty suffix without a special case - but the choice is the implementer's; what matters is that it is measured against the engine rather than reasoned about.

## Tests owed

- **A `LiveDeviceTest` case comparing these maps with the engine, reading the engine's answer at run time.** The pattern is already in that fixture: `EveryRenderingMapReturnsTheTextTheEngineReturns` writes rows to a device table and, for each expression, compares the device's answer with the same expression applied to the same value written as a literal. Do the same for `Length`, `PadLeft`, `PadRight`, `EndsWith` and `StartsWith` over a `String` column and an `IString` column, with values that tell the cases apart: a multi-character string padded wider than twice its length, an empty string, and a suffix and a prefix that differ only in case (that last pair will disagree while the collation question is open - compare case-insensitively there, or leave it to the pushdown ticket and say so). Reading the expectation from the engine needs no ruling, which is why it can be written now.
- **A golden case.** The live case is only sound if the device really pushes these operators into the server; a device that quietly left them to the engine would pass against itself. `MSSQLDeviceTranslationGoldenTests` and the files under `tests/goldens/devices/MSSQL` are where that is pinned. Add or extend the case that covers these string operators, and regenerate with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` (which rewrites the files and fails the run anyway, by design).

## TODO

- Measure first: drive the engine by hand against LocalDB and reproduce the table above, so the before and after are both measured. The route is in `AGENTS.md` and the project memory (`dataphor d4 run --in-process` over a copied `Libraries` folder).
- Correct the `String` maps: `System.Length` (line 609), `PadLeft`/`PadRight` (lines 624-627), `EndsWith` (897) and the empty-prefix clause of `StartsWith` (896).
- Correct the `IString` maps the same way: `System.Length` (721) and `PadLeft`/`PadRight` (736-739). Leave the two spellings of `Length` giving the same answer.
- Replace the comment at line 609 with one that says what it now does and why the trailing-blank problem is handled rather than avoided.
- Add the `LiveDeviceTest` case and the golden case; regenerate the goldens.
- Add a migration note: an application that reads `Length` of a column on a SQL Server device gets a different number than it did, and so does one that pads. The `Look for` cell can name the literal operator spellings (`Length(`, `PadLeft(`, `PadRight(`, `EndsWith(`, `StartsWith(`) together with a device-held table. Run `python tools/docs-migration-notes/check_notes.py` after.
- Re-measure the corpus and report which of 614, 718-721, 198 and 199 now pass; update the relevant `LiveDeviceTest.KnownFailureFamilies` entries and say in the handoff what is left of 199.
- Targeted tests: `LiveDeviceTest`, `MSSQLDeviceTranslationGoldenTests`, `DeviceTranslationGoldenTests`, by `--filter`. Name the filters in the handoff.
