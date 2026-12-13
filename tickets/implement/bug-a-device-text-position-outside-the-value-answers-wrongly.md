description: When text is held in a SQL Server or PostgreSQL database, asking for a piece of it, or putting something into it, at a position outside the text gives the wrong answer or fails the query. Dataphor itself answers in every one of those cases, and the database should give the same answer.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, src/engine/DAE/Runtime.Instructions/StringNodes.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.OperatorTranslation.sql, tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, docs/migration-notes.md
difficulty: medium
repro: verified
----
## The one thing that is wrong

The engine does not trust the position a caller gives a string operator. Every one of its own nodes pulls the position back inside the value before using it - `src/engine/DAE/Runtime.Instructions/StringNodes.cs`, where `StringSubStringNode`, `StringSubStringTernaryNode`, `StringInsertNode` and `StringRemoveNode` each run the same four lines:

```csharp
int startIndex = (int)argument2;
if (startIndex > stringValue.Length)
    startIndex = stringValue.Length;
else if (startIndex < 0)
    startIndex = 0;
```

So a position past the end of the value means "the end", a position before the start means "the start", and nothing raises.

Six operator maps - `System.SubString(String,Integer,Integer)`, `System.Insert(String,Integer,String)` and `System.Remove(String,Integer,Integer)` on each of the two SQL devices - hand the caller's position straight to the database's own function, which has neither rule. Where the position lands outside the value, the device answers something the engine does not, or the query fails.

That is the whole of this ticket: the position is not clamped. **Fix the six maps, not the engine** - the engine's clamping is the specification, being what the operators' own nodes do and what the reference documentation describes.

## What each device answers today, measured

Both halves were measured on 2026-12-13. SQL Server 2016 LocalDB, and PostgreSQL 16.2 reached twice: as raw SQL through `psql`, and end to end through a live `PostgreSQLDevice.PostgreSQLDevice` over a table of its own, each expression evaluated over the column (the device's answer) beside the same expression over the same value written as a literal (the engine's). The value is `abcdef` throughout; `v` below is that column.

| D4 expression | engine | SQL Server device | PostgreSQL device |
|---|---|---|---|
| `Insert(v, Length(v), "XY")` - appending | `abcdefXY` | **nil** | `abcdefXY` (agrees) |
| `Insert(v, -1, "XY")` | `XYabcdef` | **nil** | **the query fails** |
| `Insert(v, 10, "XY")` | `abcdefXY` | **nil** | `abcdefXY` (agrees) |
| `SubString(v, -1, 3)` | `abc` | **`ab`** | **`ab`** |
| `Remove(v, -1, 1)` | `bcdef` | **the query fails** | **the query fails** |
| `Insert(v, 2, "XY")`, `SubString(v, 2, 3)`, `SubString(v, 10, 3)`, `Remove(v, 2, 2)`, `Remove(v, 10, 1)`, `Insert("", 5, "XY")`, `Remove("", 0, 1)` | - | agrees | agrees |

The two failures:

- SQL Server raises message **537**, *Invalid length parameter passed to the LEFT or SUBSTRING function* - the `Remove` map's first half is `SubString({0}, 1, {1})` and a negative position is a negative length. (The ticket this one came from recorded 536; 537 is what the server returns.)
- PostgreSQL raises *negative substring length not allowed*, for the same reason in both its `Insert` and its `Remove` map. The engine sees it as `Transaction failure on device "PGSQLDevice.<device>". All active transactions have been rolled back.`

The three reasons the answers come out the way they do:

- T-SQL's `STUFF` returns null for a start position outside the value, at either end - `stuff(N'abcdef', 6 + 1, 0, N'XY')` is `NULL`. D4's position plus one is exactly one past the last character when the caller means "at the end", so **`STUFF` cannot append at all**, which is why the SQL Server `Insert` map answers nil for the ordinary appending call and not only for a negative position.
- `SubString(v, -1 + 1, 3)` counts the three positions 0, 1 and 2, and only two of them are inside the value, so the answer is one character short on both servers - two short for a position of -2, and so on.
- PostgreSQL's `Insert` and `Remove` maps are built on concatenation rather than on a `STUFF`, which is why appending already works there and only the negative position is wrong.

Two maps that take a position and **agree** on both servers, and are not to be touched: the two-argument `SubString` (its length argument is T-SQL's largest integer since `bug-a-device-substring-past-the-end-of-a-value-fails`, and a start position at or below zero simply yields the whole value) and `iIndexer` - `v[-1]` - which answers the empty string on both sides. Measured, including `v[-5]`, which also answers the empty string rather than failing. Those two are the evidence that this is one missing rule rather than five unrelated oddities: the maps that happen to agree are the ones whose shape makes the clamping unnecessary.

## How an application reaches it without writing a negative number

Two ways, and the first needs no unusual input at all.

**Appending with `Insert`.** `Insert(Col, Length(Col), Suffix)` is how D4 says "put this on the end", and the position it computes is exactly the one `STUFF` answers null for. An application doing that over a table held in a SQL Server device gets nil for every row. This is the arm worth the most: it is ordinary code, it reads as correct at the call site, and it answers nil silently.

**A position that came from a search.** `IndexOf` and `Pos` answer -1 when the pattern is not in the value, and the SQL Server device pushes both into the server, so `SubString(Col, IndexOf(Col, Needle), 3)` sends -1 into the map for every row that does not contain the needle. The engine answers the first three characters for those rows; the device answers two.

## The correction, with the SQL measured

One clamp, written as a `case`, substituted for the caller's position wherever a map uses it:

```
(case when {1} < 0 then 0 else {1} end)
```

Three things about it that were measured and matter:

**Do not use `greatest({1}, 0)` on PostgreSQL.** `greatest` ignores nulls - `greatest(null::int, 0)` is `0`, measured - so a `greatest` clamp makes `Insert(Col, nil, "XY")` answer `XYabcdef` where the engine answers nil. The `case` form propagates nil correctly on both servers: every nil combination was measured through the proposed SQL (nil value, nil position, nil inserted text) and each gives nil. SQL Server has no `GREATEST` before 2022 anyway.

**Only the lower clamp is needed; the engine's upper clamp is not.** For each arm, measured: a `SubString` whose start is past the end already answers the empty string on both servers, and the concatenation shape below turns a position past the end into an append on its own, which is what the engine's clamp to the value's length produces. So no map needs the value's length, and none of the six grows a character count.

**The SQL Server `Insert` map stops using `STUFF`.** No clamp rescues `STUFF`, which refuses a start position of `len + 1`; the map becomes a concatenation, the shape the PostgreSQL device already uses.

The six strings, in the doubled-brace form `SystemCatalog.d4` requires (the catalog script is itself a format string, so `{{0}}` in the file is the `{0}` the device substitutes):

`libraries/MSSQLDevice/Source/SystemCatalog.d4`, in the `System.String` block - lines 712, 721 and 723 today:

```
System.SubString(System.String, System.Integer, System.Integer)
  "SubString({{0}}, (case when {{1}} < 0 then 0 else {{1}} end) + 1, {{2}})"

System.Insert(System.String, System.Integer, System.String)
  "(SubString({{0}}, 1, (case when {{1}} < 0 then 0 else {{1}} end)) + {{2}} + SubString({{0}}, (case when {{1}} < 0 then 0 else {{1}} end) + 1, 2147483647))"

System.Remove(System.String, System.Integer, System.Integer)
  "(SubString({{0}}, 1, (case when {{1}} < 0 then 0 else {{1}} end)) + SubString({{0}}, (case when {{1}} < 0 then 0 else {{1}} end) + {{2}} + 1, 2147483647))"
```

`libraries/PGSQLDevice/Source/SystemCatalog.d4`, in the `System.String` block - lines 671, 674 and 676 today:

```
System.SubString(System.String, System.Integer, System.Integer)
  "SubString({{0}}, (case when {{1}} < 0 then 0 else {{1}} end) + 1, {{2}})"

System.Insert(System.String, System.Integer, System.String)
  "(SubString({{0}}, 1, (case when {{1}} < 0 then 0 else {{1}} end)) || {{2}} || SubString({{0}}, (case when {{1}} < 0 then 0 else {{1}} end) + 1))"

System.Remove(System.String, System.Integer, System.Integer)
  "(SubString({{0}}, 1, (case when {{1}} < 0 then 0 else {{1}} end)) || SubString({{0}}, (case when {{1}} < 0 then 0 else {{1}} end) + {{2}} + 1))"
```

`2147483647` is T-SQL's largest integer and means "the rest of the value" there, as the comment already above the two-argument `SubString` map in that file says; PostgreSQL's two-argument `substring` needs no such length.

Every case in the table above was measured against those exact strings on both servers and each one now answers what the engine answers, as did the in-range cases, the empty value, and a position of `-2`, `0`, `6` and `10`.

## What is deliberately not in scope

**`IsUpper` and `IsLower`.** The fix-stage ticket asked whether they belong here. Measured: they do not. The engine does **not** clamp for these two - `StringIsUpperNode` and `StringIsLowerNode` answer `false` outright for an index outside the value - so the clamp above is the wrong correction for them, and their divergences are mostly not about position at all. On the live PostgreSQL device, `IsUpper(v, 10)`, `IsLower(v, 10)` and `IsLower(v, -1)` all answer true where the engine answers false, `IsUpper("A1c", 1)` and `IsLower("A1c", 1)` both answer true over a digit where the engine answers false, and on SQL Server the out-of-range answer agrees with the engine only by accident (`ASCII(N'')` is null there and `0` on PostgreSQL). Those are `tickets/backlog/bug-a-sql-device-case-test-disagrees-with-the-engine`; the fourth way they disagree - both devices answer false where the engine answers nil, which is the shape of every boolean-returning map on both - stays with `tickets/backlog/bug-a-device-boolean-map-answers-false-over-a-nil-value`, which already names these two among its eighteen. Leave all four maps alone.

**The `System.IString` block of either device.** It carries the same three maps, and `IString` is not a live type - nothing defines `USEISTRING` and no `.d4` in the tree creates `System.IString`, so those maps are dormant text whose `stuff` and `||` would not work on SQL Server anyway. The existing comment above `System.CompareText(System.IString, System.IString)` in the SQL Server catalog already sets the convention: whatever restores the type has the whole block to settle. Do not edit them, and do not leave the two blocks looking inconsistent without a word saying why - one sentence beside the changed `System.String` maps is enough.

**A negative *length*.** `Remove(v, 2, -1)` raises in the engine (`.NET`'s `String.Remove` refuses) and answers `abbcdef` on the device. That is the length argument, not the position, and no arm of this ticket changes it; it is worth one line in the handoff for whoever meets it next, not a ticket of its own yet.

## The tests

Both live fixtures already carry a comparison case of exactly the right shape - `EveryCharacterCountingMapReturnsWhatTheEngineReturns`, which asks every expression of a column and of the same value as a literal and reports each disagreement - and both already carry a NOTE asking **this ticket** to extend it rather than build a second case (`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` around its `CharacterCountRows` and `CharacterCountExpressions`). Do that:

- Add the out-of-range expressions to `CharacterCountExpressions` in **both** fixtures: `SubString({0}, -1, 3)`, `Insert({0}, Length({0}), "XY")`, `Insert({0}, -1, "XY")` and `Remove({0}, -1, 1)`. The SQL Server fixture already asks `SubString({0}, 1)`, `SubString({0}, 3)` and `Remove({0}, 0, 1)`; these go beside them.
- **No new rows are needed.** Row 1 (`Alphora`) reaches all four and row 4 (the empty value) reaches the appending `Insert` by a second path, so the eleven existing rows of each fixture already reproduce every arm. Say so, and resolve the PostgreSQL fixture's NOTE rather than leaving its condition dangling: it says to share the two row lists if they are still identical after this arm lands, and they are not the same list to share - the SQL Server list carries a sixth `NeedsUnicode` field for its single-byte column that the PostgreSQL one has no use for. Amend the NOTE to record that, and amend the second NOTE, on `CharacterCountExpressions`, which currently says these three operators are left out because this ticket owns their defect.
- Add the same three operators to the shared translation-golden case `Query.Extend.OperatorTranslation` in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` and regenerate both goldens (`tests/goldens/devices/MSSQL/` and `tests/goldens/devices/PGSQL/`, with the update environment variable the fixture names). Both devices map all three, so the shared corpus can carry them - which is the point the fixture comments make about the pair: the golden pins that the device really pushes the operator into the server, and the live case pins that what it pushes answers what the engine answers. Without the golden a device that quietly left one to the engine would pass against itself.

Neither live fixture asserts an expectation of its own, so neither becomes a second oracle beside the device-coverage corpus: each expectation is read from the engine at run time.

## Two records that need correcting with it

**The device-coverage corpus's known-failure comment.** The second family in `KnownFailureFamilies` (`tests/DAE.Server.Tests/LiveDeviceTest.cs`) groups fourteen cases under `device-corpus-expectations-the-engine-contradicts` and describes them as cases "where the device and the engine agree and the recorded expectation disagrees with both". That is true of thirteen of them and not of case 509, `System.Insert(String,Integer,String)` with an index out of range: there the device answers nil, the engine answers a string, and the corpus asks for a refusal, so all three disagree. This change makes the comment true. Confirm that after the fix - the family should still match all fourteen, each still failing because the corpus wanted a refusal nobody raises - and amend the comment to name this ticket as what corrected case 509, the way the first family's comment names its own. The corpus's expectation itself is still the unsettled question that ruling carries; nothing here proposes making the engine refuse, and no recorded expectation may be edited.

**The migration notes, which means splitting a page first.** Each arm is a change an application can notice and owes an entry on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md` - one entry covering both devices, the way the `Decimal` text entry already on that page does. That page is **3,910 of its 4,000 words** (measured 2026-12-13), so there is no room for an entry, and `tools/docs-migration-notes/README.md` is explicit that the answer is to split the page rather than to cut an entry down to fit; three pages have already been split this way, each by the ticket that needed the room, and the README gives the method step by step.

The recommended split, measured: move the three entries about what a value *reads back as text* - `A D4 Date, Time or DateTime read as text...` (130 words), `Text a SQL Server device reads back for a Money, a Boolean or a Guid...` (233) and `Text both SQL devices read back for a Decimal column...` (509) - to a new sibling page `docs/migration-notes/devices-and-connections/values-rendered-as-text.md`. That leaves the parent at about 3,040 words and the child at about 990, which is room for this ticket's entry and the next few. A sibling under `devices-and-connections/` rather than a deeper folder, which is what every existing child page is. Rewrite the links inside the moved entries for the new page's folder, link the child from the parent's opening paragraph (which currently names "a value rendered as text the engine does not render" as one of this page's three subjects) and from `docs/migration-notes.md`, and move the three `tools/docs-migration-notes/pages.tsv` lines, re-keying any entry whose text the link rewrite changed.

The new entry's `Look for` cell is `` `SubString(`, `Insert(`, `Remove(` `` plus what distinguishes a call over a device column, since nothing in the D4 does: the device the table variable in the expression is held in. A query that failed with *Invalid length parameter passed to the LEFT or SUBSTRING function* or *negative substring length not allowed* was this. The `What to do` cell says what every operator-map entry on that page says: the maps are catalog data written under the device's `DAE.Registered` tag when the device is first registered, so a catalog built before this change keeps the old maps and the corrected answers arrive with a catalog rebuild or with re-creating the device; and then take out any workaround - an `Insert` at the end replaced by a concatenation because it answered nil, a position guarded with a `Max(..., 0)` before being passed in, an expression pushed back onto the engine by wrapping the column in something the device cannot translate.

## One thing to park at the site, not fix

The clamp repeats `{1}`, and the two concatenation maps repeat `{0}` twice and `{1}` four times, so what the device emits for one of these calls over a nested expression contains that expression several times over. Fine at the sizes anything here produces - the emitted SQL was read for every case measured - and the database evaluates no map in this family through an index either way. Leave a `NOTE:` at the changed maps saying it: if an application is ever found pushing a large nested expression through one of these three operators, the shape to reach for is a scalar subquery that names the position once, as the `PadLeft` and `PadRight` maps in the same file already do.

## TODO

- [ ] Edit the three `System.String` maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` to the strings above, keeping the file's tabs, CRLF line endings and byte-order-mark state.
- [ ] Edit the three `System.String` maps in `libraries/PGSQLDevice/Source/SystemCatalog.d4` the same way.
- [ ] Add the `NOTE:` about the repeated operands at the changed maps, and the one sentence saying why the dormant `System.IString` maps beside them are unchanged.
- [ ] Add `SubString`, `Insert` and `Remove` to the shared `Query.Extend.OperatorTranslation` translation case and regenerate both device goldens.
- [ ] Add the four out-of-range expressions to `CharacterCountExpressions` in both live fixtures; amend the two NOTEs in `LivePGSQLDeviceTest.cs` that this ticket's landing resolves.
- [ ] Amend the second `KnownFailureFamilies` comment in `LiveDeviceTest.cs` for case 509, after confirming the family still matches all fourteen cases.
- [ ] Split `operators-pushed-into-a-device.md` as described - new sibling page, moved entries with their links rewritten, both indexes and `pages.tsv` updated - then add this change's entry to the parent page.
- [ ] `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- [ ] `dotnet build Dataphor.slnx`, then the targeted tests: `MSSQLDeviceTranslationGoldenTests` and `PGSQLDeviceTranslationGoldenTests`, and `LiveDeviceTest` and `LivePGSQLDeviceTest` filtered to `EveryCharacterCountingMapReturnsWhatTheEngineReturns` and `TheDeviceCoverageCorpusRunsAgainstTheServer`. Both live fixtures need a server: `sqllocaldb start MSSQLLocalDB` for the first, and for the second a throwaway PostgreSQL cluster reached through `DATAPHOR_TEST_PGSQL` - `initdb` and `pg_ctl` from `C:\Program Files\PostgreSQL\16\bin` on a spare port with `--auth=trust` is enough, and a fixture that finds no server ignores itself rather than failing, which would leave the PostgreSQL half of this ticket unproved. Name the filters used in the handoff.
