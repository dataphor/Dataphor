description: Asking whether one character of a piece of text is a capital letter gives the wrong answer when the text is held in a SQL Server or PostgreSQL database - a digit or a punctuation mark is reported as both a capital and a small letter, and on PostgreSQL so is a position past the end of the text.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, src/engine/DAE/Runtime.Instructions/StringNodes.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: Four short translation strings become long ones for two operators an application written in D4 rarely asks of a database-held column at all, and the faithful answer needs the database's own case table, which still disagrees with the engine's for letters the two tables map differently - so a maintainer could reasonably record the divergence on the migration notes and leave the maps as they are.
----
## What is wrong

D4's `IsUpper(Text, Index)` asks whether one character of a piece of text is an upper-case letter, and `IsLower` whether it is a lower-case one. The engine answers them with .NET's own `Char.IsUpper` and `Char.IsLower`, and answers `false` for any index outside the text - `StringIsUpperNode` and `StringIsLowerNode` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs`.

Both SQL devices translate both operators into the same question asked a different way: take the one character, upper-case it, and compare the two characters' codes.

```
(case when (Ascii(SubString({0}, {1} + 1, 1)) = Ascii(Upper(SubString({0}, {1} + 1, 1)))) then 1 else 0 end)
```

"Unchanged by upper-casing" is not the same question as "is an upper-case letter", and the difference shows in three ways. All four maps are the same shape: `System.IsUpper(System.String, System.Integer)` and `System.IsLower(System.String, System.Integer)` in each of `libraries/MSSQLDevice/Source/SystemCatalog.d4` and `libraries/PGSQLDevice/Source/SystemCatalog.d4`.

## The three divergences, measured

Measured 2026-12-13. The PostgreSQL rows end to end through a live `PostgreSQLDevice.PostgreSQLDevice` on PostgreSQL 16.2 over a table of its own, each expression evaluated over the column beside the same expression over the same value as a literal, which is what makes the engine answer. The SQL Server rows are the SQL each map emits, run against SQL Server 2016 LocalDB - not yet through the device, which is the one thing left to confirm before writing the fix.

| D4 expression | engine | SQL Server | PostgreSQL |
|---|---|---|---|
| `IsUpper("A1c", 1)` - a digit | `false` | **`true`** | **`true`** |
| `IsLower("A1c", 1)` - the same digit | `false` | **`true`** | **`true`** |
| `IsUpper(v, 10)` - past the end of a six-character value | `false` | `false` (agrees) | **`true`** |
| `IsLower(v, 10)` | `false` | `false` (agrees) | **`true`** |
| `IsLower(v, -1)` | `false` | `false` (agrees) | **`true`** |
| `IsUpper(<a nil value>, 1)` | nil | **`false`** | **`false`** |
| `IsUpper("A1c", 0)`, `IsLower("A1c", 2)` and the ordinary in-range letters | - | agrees | agrees |

Where each comes from:

**A character with no case at all** - a digit, a space, a punctuation mark, an ideograph - is unchanged by both `Upper` and `Lower`, so both operators answer true for it, on both servers. The engine answers false for both, `Char.IsUpper` and `Char.IsLower` being true only of a cased letter in the asked-for case.

**A position outside the value** makes the inner `SubString` the empty string, and the two servers' `ASCII` of the empty string differ: SQL Server answers null, so the comparison is unknown and the `case` falls through to `0`, which is the engine's answer by accident; PostgreSQL answers `0`, so `0 = 0` is true and the map answers true. This is a sibling of `bug-a-device-text-position-outside-the-value-answers-wrongly`, which corrects `SubString`, `Insert` and `Remove` on both devices - but it is deliberately not part of it, because the engine does **not** clamp the position for these two operators and that ticket's clamp is therefore the wrong correction here. An out-of-range index is simply false.

**A nil value or a nil index** makes the whole comparison unknown on both servers, and the `case` turns unknown into `0`: both devices answer D4 false where the engine answers nil. That row is in the table for completeness and is **not an arm of this ticket**: it is the same hole in up to eighteen maps across the two devices, and `bug-a-device-boolean-map-answers-false-over-a-nil-value` already owns it and already names `IsUpper` and `IsLower` among them - the measurement above is appended to that ticket as evidence. Fixing it in these two maps alone would file the same finding twice and would prejudge a design question that ticket says may belong in the shared SQL layer rather than in the maps. So the maps this ticket rewrites must leave the absent-value answer exactly as they find it, or land after that one.

## What is expected

`IsUpper` and `IsLower` over a `String` column held in either SQL device answer what the same expression answers over a value the engine holds, for every value the column actually holds: true only for a cased letter in that case, false for anything else inside the value, and false for any index outside it. What either answers for a column holding nothing is the other ticket's, and unchanged here.

Two things to settle before writing the maps, which is why this is not already an implement ticket.

**How to ask the real question in SQL.** A character is cased when `Upper(c)` and `Lower(c)` differ, which is the test the current maps are missing; adding it answers the digit and the punctuation cases and costs one more `case` arm. That was reasoned from the measurements above, not measured.

**Whether to compare characters by code at all.** `ASCII` reads one byte's worth of code point, so it cannot tell two non-Latin-1 letters apart; SQL Server's `UNICODE` returns the UTF-16 code unit and PostgreSQL's `ascii` already returns the code point on a UTF-8 database, so both have a faithful function available. Whether to switch to it here is a small decision with a compatibility edge: the answer changes for values outside Latin-1, in the direction of agreeing with the engine.

Either way one limit survives and belongs in the entry rather than in the code: the case table doing the folding is the database server's, not Dataphor's, so a letter whose case mapping the two tables disagree about - a dotless `i` (U+0131) against an `I` - can still answer differently. The `CompareText` entry already on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md` records the same limit for the same reason.

## Scope notes

The `System.IString` block of both device catalogs carries two more copies of these maps, in a shape that would not compile on SQL Server at all. `IString` is not a live type - nothing defines `USEISTRING` and no `.d4` in the tree creates `System.IString` - and the convention in that file, set by the comment above `System.CompareText(System.IString, System.IString)`, is that whatever restores the type settles the whole block. Leave them.

The one-argument `IsUpper(String)` and `IsLower(String)`, which ask about a whole value, are mapped by neither device, so neither is affected.

A fix owes a case in each live fixture, and both already have the right shape to extend: `EveryCharacterCountingMapReturnsWhatTheEngineReturns` in `tests/DAE.Server.Tests/LiveDeviceTest.cs` and in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` reads every expectation from the engine at run time, so neither becomes a second oracle beside the device-coverage corpus. Adding `IsUpper({0}, 1)` and `IsLower({0}, 1)` to each fixture's expression list reaches two of the three arms with no new rows: those lists' row 3 is `A_B`, whose middle character is uncased, and their row 4 is the empty value, where index 1 is outside it. The nil arm is not reachable there - neither fixture has a nil row, and the comment on the PostgreSQL one records why: a nil answer is the shape of every boolean-returning map on both devices rather than anything these two lines introduce, and `bug-a-device-boolean-map-answers-false-over-a-nil-value` owns it.

A fix also owes an entry on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`. Measure that page's word count against the 4,000-word cap before planning the entry: `bug-a-device-text-position-outside-the-value-answers-wrongly` has landed and it did both of the things this sentence used to predict - it split the page, moving the three entries about what a value reads back as text to a new sibling, `values-rendered-as-text.md`, and then spent some of the room that freed on its own entry. Measured 2026-12-13 after it: the page is at 3,617 words, so there are 383 left, which is less than one entry of that page's average size. Expect to have to split again, or to write a short entry.

## Appended 2026-12-14, from the fix stage of bug-a-device-boolean-map-answers-false-over-a-nil-value

The absent-value row of the table above is settled and lands before this ticket: that one is in `implement/` now, and it adds a nil guard as a new first `when` arm to each of the eighteen translation strings, `IsUpper(String, Integer)` and `IsLower(String, Integer)` on both devices included. So the instruction in that row stands with one word changed - **the rewrite here must carry the guard forward**, not leave the absent-value answer as it finds it, because by then it will find a guarded map. Rebase the two map texts onto whatever shape that ticket leaves, and keep the `({0}) is null or ({1}) is null then null` arm in front of whatever condition this ticket writes.

That ticket also measures the page-size figure the paragraph above predicts - `operators-pushed-into-a-device.md` is still at 3,617 words - and may well be the split that frees room, so re-measure rather than planning around 383 words.

## Appended 2026-12-14, from the implement stage of bug-a-device-boolean-map-answers-false-over-a-nil-value

That ticket has landed, and the two maps this one rewrites now read, on both devices (`Lower` for `IsLower`; in the `.d4` file every brace is doubled):

```
Storage.TranslationString = "(case when ({0}) is null or ({1}) is null then null when (Ascii(SubString({0}, {1} + 1, 1)) = Ascii(Upper(SubString({0}, {1} + 1, 1)))) then 1 else 0 end)"
```

So the guard is the first `when` arm and the rewrite here goes *after* it: keep `({0}) is null or ({1}) is null then null` exactly as it stands and replace only the condition that follows. **Nothing will catch a rewrite that drops it.** The absent-value row that ticket added - row 12 of `EveryCharacterCountingMapReturnsWhatTheEngineReturns`, in both live device fixtures - asks `EndsWith` and `StartsWith` of an absent value and not these two, which that case's expression list does not reach at all, and the device-coverage corpus asks neither of them over a nil. So carry the guard by reading, and if this ticket wants a net, the cheap one is these two operators in that case's expression list.

The page-size figure is re-measured and it did **not** free room: `operators-pushed-into-a-device.md` is 3,999 words of the 4,000-word cap (measured 2026-12-14 with `python tools/docs-size-check/check_size.py --limit 1`, after that ticket's review corrected its entry's map count), that ticket's own entry having taken the 383 words the paragraph above planned around, and there is no split to inherit. One word of room is no room: this ticket's entry splits the page first. So this ticket's migration-note entry has to split that page first, or find itself another home under `docs/migration-notes/devices-and-connections/`.
