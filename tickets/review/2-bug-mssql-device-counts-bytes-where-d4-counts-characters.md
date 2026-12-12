description: For a table held in a SQL Server database, Dataphor reported the length of a piece of text as twice what it is, padded text to the wrong width, and answered "does this text end with that text" wrongly - because the translation counted bytes where the language counts characters. Fixed and measured before and after.
prereq: bug-a-failed-device-query-breaks-the-next-statement
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL, tests/goldens/devices/PGSQL, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/modernization-plan.md
difficulty: medium
repro: verified
----
## What changed, and what each change was measured to do

Nine operator maps of the SQL Server device answered as though every value were twice as long as it is, because they were built on T-SQL's `DATALENGTH` - a byte count - and a D4 `String` column became an `nvarchar` (two bytes a character) when `bug-mssql-device-text-columns-lose-characters` landed. All nine now count characters.

**The character count they all share** is `Len(cast(x as nvarchar(max)) + '.') - 1`. T-SQL has no single function for "characters, trailing blanks included": `DATALENGTH` counts bytes and `LEN` drops trailing blanks. Appending a character before measuring is what stops `LEN` dropping them; the cast to `nvarchar(max)` is what stops the append itself being truncated (measured: on a value filling an `nvarchar(4000)` column, `Len(x + '.')` is 4000 and `Len(cast(x as nvarchar(max)) + '.')` is 4001). `DataLength(x) / 2` was rejected because a column can ask for single-byte storage by name with `Storage.NativeDomainName`, one byte a character.

`libraries/MSSQLDevice/Source/SystemCatalog.d4`:

- `System.Length(System.String)` (line 609, was a `SQLCallOperator` naming `DataLength`, now a translation string) and `SQLDevice.Length(SQLDevice.SQLText)` (line ~682, the unbounded text type, which this device declares `ntext` - a type `LEN` refuses and which cannot be concatenated, so the cast is doing two jobs there).
- The four `System.PadLeft` and `System.PadRight` signatures over `String`.
- `System.LastIndexOf` and `System.LastPos`, which used bare `Len` and so were short by however many trailing blanks the value carried.
- `System.StartsWith` and `System.EndsWith`, rewritten as a prefix and a suffix test (`Left`/`Right` plus a comparison) rather than arithmetic over a found position. Two reasons: `CHARINDEX` reports the **first** occurrence, so `EndsWith('abcabc', 'abc')` could never be right as position arithmetic; and the `Len({1}) <> 0` guard both maps carried answered false for an empty pattern where the engine answers true. The `'.'` appended to **both sides** of the comparison is load-bearing - T-SQL compares character strings blank-padded, so without it a pattern that is the value plus a trailing blank (`'ab '` against `'ab'`) compares equal and both operators answer true where the engine answers false.

`libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs` - `MSSQLPos` and `MSSQLIndexOf` tested their pattern for emptiness with `pattern = ''`, and T-SQL compares blank-padded, so a pattern of nothing but blanks took the empty branch: `Pos(' ', 'a b')` answered 0 where the engine answers 1. The test is `DataLength(pattern) = 0` now - a byte count used for the one thing a byte count answers correctly.

## The measurement, before and after

Measured by hand against SQL Server 2016 LocalDB on 2026-12-12, driving the built CLI (`dataphor d4 run --in-process` over a copied `Libraries` folder, the route the project memory records), comparing each expression over a device-held column with the same expression over the same value written as a literal - so the right-hand column is the engine's own answer. 330 probes: eleven values, two column types (`nvarchar` and a `varchar(30)` asked for with `Storage.NativeDomainName`), fifteen expressions.

| expression | before | after | the engine |
|---|---|---|---|
| `Length("Alphora")` | `14` | `7` | `7` |
| `Length("I am your father")` | `32` | `16` | `16` |
| `PadLeft("Four", 10)` | `"  Four"` | `"      Four"` | `"      Four"` |
| `PadRight("Four", 10, "x")` | `"Fourxx"` | `"Fourxxxxxx"` | `"Fourxxxxxx"` |
| `EndsWith("Alphora", "ora")` | `false` | `true` | `true` |
| `EndsWith("Four", "Four")` | `false` | `true` | `true` |
| `EndsWith("abcabc", "abc")` | `false` | `true` | `true` |
| `EndsWith("", "")` | `false` | `true` | `true` |
| `StartsWith("", "")` | `false` | `true` | `true` |
| `StartsWith("ab", "ab ")` | `false` | `false` | `false` |
| `LastIndexOf("ab ", "b")` | `0` | `1` | `1` |
| `Pos(" ", "a b")` | `0` | `1` | `1` |
| `SQLDevice.Length(<ntext>)` of `"Alphora"` | `14` | `7` | `7` |

**One thing the ticket predicted differently and the measurement corrected**: the ticket expected `EndsWith("Four", "Four")` to be true before the fix, reasoning that the position arithmetic agrees when the two strings are the same length. It was false. The reason is in the generated SQL: an all-ASCII literal is written bare (no `N` prefix, by `bug-mssql-device-sends-single-byte-string-literals`'s design), so `DataLength(col + '1')` was twice the characters while `DataLength('Four' + '1')` was once - the two sides were in different units, and **`EndsWith` was false for every value it was given**, not only for unequal-length ones.

After the fix, over both column types and all eleven values, the only remaining disagreements with the engine are the two recorded below, neither of them this ticket's.

## Device-coverage corpus: six checks moved

Run through `LiveDeviceTest` against the same server, on a database the fixture empties at the start: **962 checks apply (210 `Type`, 752 `Operator`), 901 pass and 61 fail (5 `Type`, 56 `Operator`)**, where the same run before this change was 895 passing and 67 failing. The six that moved are exactly the six this ticket owned: **614** (`Length`), **718, 719, 720, 721** (`PadLeft` and `PadRight`), **198** (`EndsWith`). **199 remains**, now reporting only its case-sensitivity half (*Not comparing Case Sensitively*) - the suffix half it also asserted now passes - and so do **751 and 752** (`StartsWith`), all three being `tickets/blocked/device-pushdown-comparison-and-order-semantics`' question rather than work. `611` and `612`, the only corpus checks over `LastIndexOf` and `LastPos`, fail on their own text (*Unterminated string constant*) and say nothing about the device either way.

`LiveDeviceTest`'s remarks carry the new measurement, and `docs/users-guide/dataphor-service.md` and `docs/modernization-plan.md` had figures and an example that this change made untrue; both are corrected. No entry of `KnownFailureFamilies` needed changing: none of the six matched a family (they were among the 27 the coverage ticket attributes check by check, now 21), and all seven families still match - 12, 14, 3, 6, 2, 1 and 2 cases, 40 of the 61. `5-bug-mssql-device-operator-coverage-failures` still owns the final reconciliation of that list.

## Tests added

| test | what it verifies |
|---|---|
| `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` (new) | All nine maps answer what the engine answers, over eleven values and both column types - `nvarchar` and the `varchar(30)` escape hatch. Every expectation is read from the engine at run time, so the case needs no ruling on any recorded corpus expectation. Needs `DATAPHOR_TEST_MSSQL`; ignored with a reason without it. |
| `DeviceTranslationGoldenTests`, `Query.Extend.OperatorTranslation` (extended) | That the device really **pushes** `Length`, `PadLeft` ×2, `PadRight` ×2, `EndsWith`, `StartsWith`, `LastIndexOf` and `LastPos` into the server, which is what makes the live case above sound - a device that quietly left one to the engine would pass there against itself. No server needed. |
| `DeviceTranslationGoldenTests`, `Query.Extend.TextRead` (extended) | `SQLDevice.Length` over an unbounded text column, the one changed map the live case cannot reach: a row extractor over a table holding such a column is a plan no SQL device supports, so there is no shape in which the live fixture can read one value of it. |

Nothing else was added. No test pins the registration script's syntax or the comment text; the two golden fixtures and the live fixture all register the device and would fail on a bad script.

**The golden corpus is shared with the PostgreSQL device**, so both devices' copies of those two files were regenerated (`DATAPHOR_UPDATE_DEVICE_GOLDENS=1`, which rewrites and then fails the run by design). The PostgreSQL diffs are new coverage of that device's existing SQL, not a change to it - and reading them is what found the first ticket below.

## Known gaps, and what review should look at first

- **`IndexOf` and `Pos` have no golden.** They are the two of the nine the shared corpus cannot carry: the PostgreSQL device maps neither (its `System.IndexOf` line is commented out), so a case naming them would be untranslatable on one of the two devices. What stands in for it is the measurement - both disagreed with the engine before the fix and agree after, which only a pushed-down expression can do - and the live case covers them. If review wants a golden, it needs a per-device case hook in `DeviceTranslationGoldenTests`, whose corpus is a `static` field feeding a single test; that is a change to the fixture's shape, not an addition to the corpus.
- **An empty pattern to `IndexOf`/`Pos` still answers 0 where the engine answers -1**, whatever the string it is looked for in. Measured both ways; which is right is not obvious (.NET's own `"xyz".IndexOf("")` is 0, so the engine may be the odd one), no corpus check covers it, and the ticket said to record rather than guess. Recorded as a `NOTE:` on `MSSQLPos`, and the live case leaves those two expressions out where the pattern is empty - there and only there - saying why and where.
- **The whole `IString` half of the ticket is inert, and the ticket was wrong about it.** Lines 698 to 770 of `SystemCatalog.d4` are inside a `/* */` block comment, so `System.Length(System.IString)` and the four `IString` pads are registered by nothing. Nor could they be reached: there is no `System.IString` scalar type in the catalog at all (measured: `ScalarTypes` has no row whose `Name` contains `IString`), the lexer has no production for the `"..."i` literal the type needs, and the coverage script `IStringLibrary` is a recorded known failure for exactly that (`coverage-manifest.json`, owner `test-pre-3-1-scripts-policy`). A note above the `/*` says so, so that the next reader who greps for one of those map lines does not re-derive the same wrong conclusion. **Nothing was changed inside the comment.**
- **Three maps still use `DataLength` as a length argument, deliberately**: `System.SubString(String, Integer)`, `System.Remove` and `SQLDevice.SubString(SQLText, Integer)` pass `DataLength(x) - n` as the *length* to T-SQL's `SUBSTRING`, and a length larger than what is left of the value is exactly what that function wants. Narrowing them to a true character count would make the first ticket below more reachable, not less. Review should check that reasoning rather than the maps' symmetry with the rest.
- **The `nvarchar(max)` cast appears twice in each pad map** (once in the comparison, once in the pad width), which is verbose. A translation string is catalog data and cannot be factored; the comment at `System.Length` says so and asks that the copies be kept identical. If review prefers the shorter `Len(x + '.') - 1` without the cast, the cost is measured and stated above: a value filling an `nvarchar(4000)` column reports one character fewer.
- **`Reverse()` in `LastIndexOf` and `LastPos` was not re-examined.** Those two now count characters correctly, and `LastIndexOf('abcabc', 'abc')` is right, but the shape is still position arithmetic over `CHARINDEX(Reverse(p), Reverse(s))` rather than the suffix test `EndsWith` got. It agreed with the engine on every value measured; no corpus check covers either operator.

## Two tickets filed

- `tickets/backlog/bug-pgsql-device-prefix-and-suffix-tests-answer-wrongly` - the PostgreSQL device has the same two `StartsWith`/`EndsWith` defects that are not about byte counts (an empty pattern answers false; `EndsWith` asks where the pattern is *first* found, so a repeated suffix answers false). Read off its regenerated golden, `repro: static`, with what would confirm it named. The greater part of that ticket is the architectural rung: `LivePGSQLDeviceTest` has **no sibling** of the live case added here, which is why these were found by reading SQL rather than by a test.
- `tickets/backlog/bug-a-device-substring-past-the-end-of-a-value-fails` - `SubString(S, 1)` and `Remove(S, 0, 1)` over a column holding the empty string **raise a database error** where the engine answers `''` (measured). One root cause on each device, the negative length argument described above. Not fixed here: it is a different mechanism from this ticket's, and the fix wants its own measurement on both servers.

## What review should run

Build first, then one set. The implement stage ran, by filter: `LiveDeviceTest` (6 cases, 5 passing and the corpus case reporting its roll-up as a warning, which VSTest shows as skipped; `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'` after `sqllocaldb start MSSQLLocalDB`; 2 minutes, almost all of it the corpus), `DeviceTranslationGoldenTests|MSSQLDeviceTranslationGoldenTests` (14 cases, both device subclasses), `ParserRoundTripCorpusTest` (719 cases - it parses every `.d4` in the tree, including the file this ticket edits) and `MSSQLVersionMatrixTest|DeviceColumnTypeMappingTests|MSSQLTextParameterTest` (81 cases, the other fixtures that register this device and start it). All passing. The ring wider is the rest of the device and translation area; the three `Transaction.Atomicity.Test*MSSQL*` coverage scripts are the only coverage scripts that need a server, and no coverage script creates a SQL Server device otherwise, so the D4 corpus is not in this change's blast radius.

Documentation gates, all clean: `python tools/docs-migration-notes/check_notes.py` (314 entries, 0 errors - the new entry is on `devices-and-connections.md` with its `pages.tsv` line), `python tools/docs-size-check/check_size.py`, `python tools/docs-link-check/check_links.py`, and `python -m unittest discover -s tools/docs-migration-notes`.
