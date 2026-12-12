description: For a table held in a SQL Server database, Dataphor reported the length of a piece of text as twice what it is, padded text to the wrong width, and answered "does this text end with that text" wrongly - because the translation counted bytes where the language counts characters. Fixed and measured before and after.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL, tests/goldens/devices/PGSQL, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/modernization-plan.md
repro: verified
----
## What the finished work is

Nine operator maps of the SQL Server device answered as though every value were twice as long as it is, because they were built on T-SQL's `DATALENGTH` - a byte count - and a D4 `String` column became an `nvarchar` (two bytes a character) when `bug-mssql-device-text-columns-lose-characters` landed. All nine count characters now, and each was measured against a live server before and after.

**The character count they all share** is `Len(cast(x as nvarchar(max)) + '.') - 1`. T-SQL has no single function for "characters, trailing blanks included": `DATALENGTH` counts bytes and `LEN` drops trailing blanks. Appending a character before measuring is what stops `LEN` dropping them; the cast to `nvarchar(max)` is what stops the append itself being truncated (measured: on a value filling an `nvarchar(4000)` column, `Len(x + '.')` is 4000 and `Len(cast(x as nvarchar(max)) + '.')` is 4001). `DataLength(x) / 2` was rejected because a column can ask for single-byte storage by name with `Storage.NativeDomainName`, one byte a character.

The maps changed, in `libraries/MSSQLDevice/Source/SystemCatalog.d4`:

- `System.Length(System.String)` and `SQLDevice.Length(SQLDevice.SQLText)` - the unbounded text type, which this device declares `ntext`, a type `LEN` refuses and which cannot be concatenated, so the cast does two jobs there.
- The four `System.PadLeft` and `System.PadRight` signatures over `String`.
- `System.LastIndexOf` and `System.LastPos`, which used bare `Len` and so were short by however many trailing blanks the value carried.
- `System.StartsWith` and `System.EndsWith`, rewritten as a prefix and a suffix test (`Left`/`Right` plus a comparison) rather than arithmetic over a found position, because `CHARINDEX` reports the **first** occurrence - so `EndsWith('abcabc', 'abc')` could never be right as position arithmetic - and because the `Len({1}) <> 0` guard both maps carried answered false for an empty pattern where the engine answers true. The `'.'` appended to **both sides** of the comparison is load-bearing: T-SQL compares character strings blank-padded, so without it a pattern that is the value plus a trailing blank (`'ab '` against `'ab'`) compares equal and both operators answer true where the engine answers false.

And in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs`: `MSSQLPos` and `MSSQLIndexOf` tested their pattern for emptiness with `pattern = ''`, and T-SQL compares blank-padded, so a pattern of nothing but blanks took the empty branch - `Pos(' ', 'a b')` answered 0 where the engine answers 1. The test is `DataLength(pattern) = 0` now, a byte count used for the one thing a byte count answers correctly.

## The measurement

Measured by hand against SQL Server 2016 LocalDB on 2026-12-12, driving the built CLI (`dataphor d4 run --in-process` over a copied `Libraries` folder), comparing each expression over a device-held column with the same expression over the same value written as a literal - so the right-hand column is the engine's own answer. 330 probes: eleven values, two column types (`nvarchar` and a `varchar(30)` asked for with `Storage.NativeDomainName`), fifteen expressions.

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

**One thing the fix ticket predicted differently and the measurement corrected**: it expected `EndsWith("Four", "Four")` to be true before the fix, reasoning that the position arithmetic agrees when the two strings are the same length. It was false, because an all-ASCII literal is written bare (no `N` prefix) while the column is Unicode, so the two sides of the comparison were in different units - and **`EndsWith` was false for every value it was given**, not only for unequal-length ones.

## Device-coverage corpus: six checks moved

Through `LiveDeviceTest` against the same server, on a database the fixture empties at the start: **962 checks apply (210 `Type`, 752 `Operator`), 901 pass and 61 fail (5 `Type`, 56 `Operator`)**, where the same run before this change was 895 passing and 67 failing. The six that moved are exactly the six this ticket owned: **614** (`Length`), **718-721** (`PadLeft` and `PadRight`), **198** (`EndsWith`). **199** remains, now reporting only its case-sensitivity half, and so do **751** and **752** (`StartsWith`), all three being `tickets/blocked/device-pushdown-comparison-and-order-semantics`' question rather than work. `611` and `612`, the only corpus checks over `LastIndexOf` and `LastPos`, fail on their own text (*Unterminated string constant*) and say nothing about the device either way. No `KnownFailureFamilies` entry needed changing, and the fixture itself proves that: an entry whose pattern stops matching fails the case.

## Tests

| test | what it verifies |
|---|---|
| `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` (new) | All nine maps answer what the engine answers, over eleven values and both column types. Every expectation is read from the engine at run time, so the case needs no ruling on any recorded corpus expectation. Needs `DATAPHOR_TEST_MSSQL`; ignored with a reason without it. |
| `DeviceTranslationGoldenTests`, `Query.Extend.OperatorTranslation` (extended) | That the device really **pushes** `Length`, `PadLeft` x2, `PadRight` x2, `EndsWith`, `StartsWith`, `LastIndexOf` and `LastPos` into the server - which is what makes the live case above sound, since a device that quietly left one to the engine would pass there against itself. No server needed. |
| `DeviceTranslationGoldenTests`, `Query.Extend.TextRead` (extended) | `SQLDevice.Length` over an unbounded text column, the one changed map the live case cannot reach: a row extractor over a table holding such a column is a plan no SQL device supports. |

The golden corpus is shared with the PostgreSQL device, so both devices' copies of those two files were regenerated. The PostgreSQL diffs are new coverage of that device's existing SQL, not a change to it - and reading them is what found the first ticket below.

## Documentation

An entry on `docs/migration-notes/devices-and-connections.md` (with its `pages.tsv` line) says what an application that was written against the old answers has to look for, and that a catalog built before this change keeps the old maps until it is rebuilt. `docs/users-guide/dataphor-service.md` and `docs/modernization-plan.md` carried figures and an example this change made untrue; both are corrected.

## Known gaps left behind, deliberately

- **`IndexOf` and `Pos` have no golden.** The shared corpus cannot carry them: the PostgreSQL device maps neither, so a case naming them would be untranslatable on one of the two devices. What stands in for it is the measurement - both disagreed with the engine before the fix and agree after, which only a pushed-down expression can do - and the live case covers them.
- **Three maps still use `DataLength` as a length argument**, deliberately: `System.SubString(String, Integer)`, `System.Remove` and `SQLDevice.SubString(SQLText, Integer)` pass `DataLength(x) - n` as the *length* to T-SQL's `SUBSTRING`, and a length larger than what is left of the value is exactly what that function wants. Narrowing them to a true character count would make `bug-a-device-substring-past-the-end-of-a-value-fails` more reachable, not less.
- **The whole `IString` half of the original ticket is inert.** Those map lines are inside a block comment, registered by nothing, and there is no `System.IString` scalar type in the catalog, no lexer production for the `"..."i` literal it needs, and a recorded known failure (`IStringLibrary`) for exactly that. A note above the comment says so; nothing inside it was changed.
- **`Reverse()` in `LastIndexOf` and `LastPos` was not re-examined.** Both count characters correctly now and agreed with the engine on every value measured, but the shape is still position arithmetic over `CHARINDEX(Reverse(p), Reverse(s))` rather than the suffix test `EndsWith` got.

## Review findings

Reviewed the implement diff (`ticket(implement): bug-mssql-device-counts-bytes-where-d4-counts-characters`) by reading the generated SQL of every changed map against T-SQL's own rules, measuring the ones whose answer was not obvious directly on SQL Server 2016 LocalDB, reading the engine's own string instructions as the specification, and running the device and translation area. Build clean (`dotnet build Dataphor.slnx`, 0 errors).

**Checked and sound.** Each of the nine rewritten translations, by hand, for the cases the measurement table does not name: a pattern longer than the value (`Left`/`Right` return the whole value, so the comparison is false, which is right); a pattern with trailing blanks against `CHARINDEX`, which does not blank-pad and so is right; `Reverse` preserving trailing blanks, which makes the `LastIndexOf` arithmetic come out right on a value carrying them; nil propagation, each expression being null-in-null-out as the maps it replaced were. `LEN` over `nvarchar(max)` returns `bigint` rather than `int`, and that value flows into `SPACE`, `REPLICATE`, `LEFT`, `RIGHT` and back into a D4 `Integer` column - all five paths are exercised by the live case and pass, so the implicit narrowing is not a latent failure. The three maps the handoff says were left on `DataLength` deliberately: the reasoning holds, a length argument larger than the rest of the value is what `SUBSTRING` wants, and narrowing them would make the already-filed substring ticket more reachable. The claim that no `KnownFailureFamilies` entry needed changing is proved by the fixture itself, which fails on a family whose pattern stops matching. `nvarchar(max)` needs SQL Server 2005, and the device still knows how to emit a 7.0 dialect - but the supported minimum is 2022 and the device already emits `nvarchar(max)` for any unbounded `String` column, so this adds no version floor that was not already there. No architecture page describes these maps, and no document outside the three the diff touched still says `Length` emits `DATALENGTH`.

**Fixed in this pass (minor).** The implement commit added a UTF-8 byte-order mark to `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs`, which had none - the project's source-hygiene rule is to preserve each file's byte-order-mark state. Removed; that file's diff is now only its real content change. The migration-note entry listed `IString` among the column types that became Unicode on this device, which the same commit's own finding contradicts (there is no such type); corrected, and the entry's `pages.tsv` key re-keyed for the new text.

**Found, measured, and reverted rather than landed - the one real defect in the diff's own area.** `MSSQLPos` and `MSSQLIndexOf` answer `0` for a pattern that really is empty, where the engine answers `-1`; the implement handoff recorded this as "not obvious ... .NET's own `"xyz".IndexOf("")` is 0, so the engine may be the odd one". The engine is not the odd one: `StringUtility` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs` reads `searchFor == String.Empty ? -1 : stringValue.IndexOf(searchFor)` and its `LastIndexOf` and both start-index overloads carry the same guard, so `-1` is a decision D4 wrote down rather than an accident of the framework. **But the device-coverage corpus records `0`**: check 722 carries the row `{ "", "", 0 }` and passes on this device today. Changing the arm (one token) and re-running moved the roll-up from 901/61 to 900/62, the one check that moved being 722. That is a recorded expectation this project's rules forbid resolving without a ruling, so the change was reverted, the evidence recorded as a `NOTE:` on `MSSQLPos`, the reason the live case leaves those two expressions out for an empty pattern rewritten to say what it actually is, and an arm appended to `tickets/blocked/device-corpus-expectations-the-engine-contradicts` - where it is the first entry whose check **passes** today, so the ruling there now decides whether a passing check should be made to fail.

**Filed (major, past the bar).** `tickets/backlog/bug-mssql-device-text-search-matches-wildcards` - the device's two `SQLDevice.Pos`/`SQLDevice.IndexOf` maps over its unbounded text type drop the caller's text into `PATINDEX`, which takes a *pattern*, so `_`, `%` and `[` are wildcards. Measured on the server, against an `ntext` column holding `orderXid here`: `order_id`, `%` and `[o]rder` all answer `0` where the engine answers `-1`, and a plain word answers correctly. Pre-existing and untouched by this diff - read in the same pass over the same file - and a different mechanism from this ticket's, with no open ticket on those two lines (checked by grepping every working stage for the file and the symbols). The PostgreSQL device's maps for the same two operators use `position(… in …)` and need nothing.

**Recorded as a tripwire, not filed.** Padding a device-held value to a width above 4,000 characters silently returns 4,000: T-SQL caps the concatenation of two bounded `nvarchar` values there. Measured both ways on 2026-12-12 - a 4,000-character value padded to 4,005 comes back 4,000 long from a bounded column and 4,005 long from an `nvarchar(max)` one - and the maps gave the same wrong answer before this change by the other route, so it is not a regression. It needs a `String` column declared near 4,000 characters *and* a pad width above that, which is an input nobody has rather than a dormant code path, so it is a `NOTE:` above the four pad maps naming the fix and what the fix costs (the result stops being usable as an index key).

**Considered and not acted on.** `StartsWith` is still not index-friendly - `Left(cast(col as nvarchar(max)), n) = …` cannot seek, where a `LIKE 'prefix%'` could - but the map it replaced could not seek either, so this is an improvement to make, not a regression to report, and there is no measurement saying any deployment is waiting on it. The device's `LIsMSSQL70` branch now receives `nvarchar(max)` from the shared block above it; left alone for the version reason given above. The empty-pattern answer of the `SQLText` `Pos`/`IndexOf` maps (`PATINDEX('%%', …)` is 1, so they answer 0) is the same unsettled question as check 722 and is named in the new ticket as belonging to the blocked ruling, not to that ticket.

**Tests.** No test was cut: the live case is the reproduction of the defect at the lowest layer that shows it, and the two golden extensions pin the pushdown contract that makes the live case sound rather than restating the implementation - neither mocks anything the repository owns. None was added either, the one defect found being reverted rather than landed and the one filed being a different mechanism that owes its own reproduction. The live case's carve-out for an empty pattern was kept, with its reason rewritten to name the contradiction and the ruling instead of calling it an open question at the site.

**Ran once, after the fixes** (one ring wider than the implement stage's filters, `DATAPHOR_TEST_MSSQL` pointed at LocalDB): `LiveDeviceTest`, `DeviceTranslationGoldenTests`, `MSSQLDeviceTranslationGoldenTests`, `PGSQLDeviceTranslationGoldenTests`, `DeviceColumnTypeMappingTests`, `MSSQLTextParameterTest`, `MSSQLVersionMatrixTest`, `MSSQLStoreConnectionStringTest`, the four `DeviceClassAttribute*` fixtures, `DeferredDeviceStopTest` and `ParserRoundTripCorpusTest` (which parses the `.d4` file this ticket edits, this device's `SystemCatalog.d4` being one of the three the pass formats as the template it is) - **818 passing, 0 failing**, 2 m 41 s, plus a re-run of the live and golden fixtures after the revert, which restored the 901/61 roll-up. The coverage scripts are outside the blast radius: the three `Transaction.Atomicity.Test*MSSQL*` scripts are the only ones that need a server and none creates a SQL Server device otherwise. Documentation gates all clean: `check_notes.py` (314 entries, 0 errors), `check_size.py`, `check_links.py`, and the migration-notes unit tests.

**No pre-existing failures surfaced**, so nothing was written to `tickets/.pre-existing-error.md`.

## Tickets this work filed

- `tickets/backlog/bug-pgsql-device-prefix-and-suffix-tests-answer-wrongly` (implement stage) - the PostgreSQL device has the same two `StartsWith`/`EndsWith` defects that are not about byte counts. The greater part of it is the architectural rung: `LivePGSQLDeviceTest` has no sibling of the live case added here, which is why these were found by reading SQL rather than by a test.
- `tickets/backlog/bug-a-device-substring-past-the-end-of-a-value-fails` (implement stage) - `SubString(S, 1)` and `Remove(S, 0, 1)` over a column holding the empty string raise a database error where the engine answers `''`, on both devices, from the negative length argument described above.
- `tickets/backlog/bug-mssql-device-text-search-matches-wildcards` (review stage) - the `PATINDEX` wildcard defect described in the findings.
