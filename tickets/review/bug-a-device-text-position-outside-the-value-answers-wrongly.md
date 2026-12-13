description: Asking for a piece of a piece of text, or putting something into it, at a position outside the text used to give the wrong answer or fail the query when the text was held in a SQL Server or PostgreSQL database. The six translations involved now pull the position back inside the text first, the way Dataphor itself does.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.OperatorTranslation.sql, tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, docs/migration-notes/devices-and-connections/values-rendered-as-text.md, tools/docs-migration-notes/pages.tsv, docs/migration-notes.md, docs/README.md
----
## What landed

Six operator maps - `System.SubString(String,Integer,Integer)`, `System.Insert(String,Integer,String)` and `System.Remove(String,Integer,Integer)` in the `System.String` block of each of the two SQL devices' `SystemCatalog.d4` - handed the caller's position straight to the database's own function. The engine does not: every one of its own nodes pulls the position back inside the value first (`StringSubStringNode`, `StringSubStringTernaryNode`, `StringInsertNode` and `StringRemoveNode` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs` each run the same four lines), so a position below zero means the start of the value, one past the end means the end, and nothing raises. Each of the six now substitutes `(case when {1} < 0 then 0 else {1} end)` wherever it used the caller's position, and the SQL Server `Insert` map is a concatenation rather than a `STUFF`.

The engine was not touched. Its clamping is the specification - it is what the operators' own nodes do and what the reference documentation describes - so the fix is entirely in the two catalog scripts.

**The SQL Server `Insert` map changed shape as well as gaining the clamp.** No clamp rescues `STUFF`, which returns null for a start position outside the value at either end, and D4's position plus one is exactly one past the last character when the caller means "at the end" - so that map could not append at all. It is now the same concatenation the PostgreSQL device already used.

Only the lower bound is written out. The engine also clamps a position past the end down to the value's length, and no map needs to: `SUBSTRING`/`substring()` already answer the empty string for a start past the end, and the concatenation shape turns a position past the end into an append, which is what the engine's upper clamp produces. So none of the six grows a character count.

## What was measured, and how

Every position below was checked on SQL Server 2016 LocalDB (`sqlcmd` against `(localdb)\MSSQLLocalDB`) and on a throwaway PostgreSQL 16.2 cluster (`initdb --auth=trust`, port 15418), as raw SQL, against the value `abcdef`, and separately end to end through both live device fixtures. The raw-SQL scripts are in the scratchpad only; the table is the record.

| position | engine | new SQL, both servers | old SQL |
|---|---|---|---|
| `SubString(v, -2, 3)` / `(v, -1, 3)` / `(v, 0, 3)` | `abc` | `abc` | `ab` for `-1`, `a` for `-2` |
| `SubString(v, 2, 3)` | `cde` | `cde` | agreed |
| `SubString(v, 6, 3)` / `(v, 10, 3)` | `''` | `''` | agreed |
| `Insert(v, -1, "XY")` | `XYabcdef` | `XYabcdef` | nil on SQL Server, the query failed on PostgreSQL |
| `Insert(v, 2, "XY")` | `abXYcdef` | `abXYcdef` | agreed on PostgreSQL, nil on SQL Server |
| `Insert(v, 6, "XY")` - appending | `abcdefXY` | `abcdefXY` | agreed on PostgreSQL, **nil** on SQL Server |
| `Remove(v, -1, 1)` | `bcdef` | `bcdef` | the query failed on both |
| `Remove(v, 2, 1)` | `abdef` | `abdef` | agreed |
| `Remove(v, 6, 1)` / `(v, 10, 1)` | `abcdef` | `abcdef` | agreed |

Three things measured that the comments at the site now carry, because each one decided how the clamp is written:

- **`stuff(N'abcdef', 6 + 1, 0, N'XY')` is `NULL`**, which is why the SQL Server `Insert` map stopped using `STUFF` rather than gaining a clamp around it.
- **`greatest(null::int, 0)` is `0`** on PostgreSQL, so a `greatest` clamp would stop a nil position propagating. The `case` form was checked for every nil combination on both servers - nil value, nil position, nil inserted text - and each gives nil. SQL Server has no `GREATEST` before 2022 in any case.
- **The new SQL Server `Insert` map inherits T-SQL's silent 4,000-character cap on concatenating bounded `nvarchar` values**, and `STUFF` capped the same case to the same 4,000, its result taking the type of its first argument. Measured on a value filling an `nvarchar(4000)`: both shapes answer 4,000, and the `nvarchar(max)` an unbounded `String` column is answers 4,002. Not a change, so it is parked as a `NOTE:` rather than fixed.

## The tests, and what each verifies

Both live fixtures already carried a comparison case of the right shape and a NOTE asking this ticket to extend it rather than build a second case. That is what happened; no new test case was added, and no new row either.

- `CharacterCountExpressions` in **both** `LiveDeviceTest.cs` and `LivePGSQLDeviceTest.cs` gained `SubString({0}, -1, 3)`, `Insert({0}, Length({0}), "XY")`, `Insert({0}, -1, "XY")` and `Remove({0}, -1, 1)`. `EveryCharacterCountingMapReturnsWhatTheEngineReturns` asks each of them of a device-held column and of the same value written as a literal, which the engine evaluates, and reports every disagreement - so it is the reproduction of all four arms on both devices. Neither fixture asserts an expectation of its own, so neither becomes a second oracle beside the device-coverage corpus.
- **No row was added, and the handoff's claim is that the eleven existing rows of each fixture reach every arm.** Row 1 (`Alphora`) reaches all four and row 4 (the empty value) reaches the appending `Insert` by a second path. This is the arithmetic the ticket predicted and the passing run is consistent with it, but *the test does not prove per-row reachability* - a reviewer wanting that proven has to read the row list against the four expressions, which is cheap and worth doing.
- `Query.Extend.OperatorTranslation` in `DeviceTranslationGoldenTests.cs` gained `SubString(Name, 1, 3) Middle`, `Insert(Name, 1, "XY") Inserted` and `Remove(Name, 1, 2) Removed`, and both goldens were regenerated. This is the half the live case cannot prove: the live case reads its expectation from the engine, so a device that quietly left one of the three to the engine would pass against itself. The regenerated goldens show the clamp in the SQL each device sends. Both devices map all three, which is why the *shared* corpus can carry them, unlike `IndexOf` and `Pos`.

### Targeted tests run, and the filters used

Build first, `dotnet build Dataphor.slnx` - clean, 0 errors.

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|(FullyQualifiedName~LiveDeviceTest&Name=EveryCharacterCountingMapReturnsWhatTheEngineReturns)"
    with DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'   -> 17 passed

dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest&Name=EveryCharacterCountingMapReturnsWhatTheEngineReturns"
    with DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15418;Username=postgres;Password='        -> 1 passed

dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest&Name=TheDeviceCoverageCorpusRunsAgainstTheServer"      -> reported, see below
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest&Name=TheDeviceCoverageCorpusRunsAgainstTheServer" -> reported, see below
```

Both corpus cases report their roll-up as a warning, which VSTest shows as Skipped; both passed their family assertions. The two corpus runs predate the last edit to the catalog scripts, which was comment text only; the build and both live fixtures ran against the catalog as it now stands.

`python tools/docs-migration-notes/check_notes.py` - 336 entries on 32 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 60 files, 0 over the limit. `python tools/docs-link-check/check_links.py` - 4,285 links, 0 errors.

## The two records corrected with it

**`KnownFailureFamilies` in `LiveDeviceTest.cs`.** The second family's comment described its fourteen cases as ones "where the device and the engine agree and the recorded expectation disagrees with both", which was untrue of case 509 - `Insert(String,Integer,String)` with an index out of range - where the device answered nil, the engine answered a string and the corpus asked for a refusal, so all three disagreed. The comment now says so and names this ticket as what corrected it. **Confirmed after the fix:** the family matches exactly fourteen cases and they are the fourteen its comment names (509, 724, 725, 770, 772, 773, 922, 923, 931, 932, 945, 946, 949, 950), each still failing because the corpus wanted a refusal nobody raises. The SQL Server roll-up is the same 962 applicable / 899 succeeded / 63 failed recorded in `AGENTS.md`, so no corpus case flipped in either direction.

**Two NOTEs in `LivePGSQLDeviceTest.cs`** whose condition this landing resolves. The one on `CharacterCountRows` said this ticket's PostgreSQL arm would add rows and asked for the two fixtures' row lists to be shared if they were still identical afterwards; it now records that no row was needed and that the lists are the same eleven values but not the same list to share, the sibling's rows carrying a sixth `NeedsUnicode` field for its single-byte column that this fixture has no use for. The one on `CharacterCountExpressions` said the three operators were left out because this ticket owned their defect; it now says they are in, and what the four shapes are.

## The migration notes, and the page split that had to come first

`docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md` was 3,910 of its 4,000 words, so there was no room for an entry. Split as the ticket specified and as `tools/docs-migration-notes/README.md` prescribes: the three entries about what a value *reads back as text* moved to a new sibling page `docs/migration-notes/devices-and-connections/values-rendered-as-text.md`. Measured after: parent **3,617** words, child **1,072**.

None of the three moved rows held a link, so none was rewritten for the new folder. One *was* re-keyed: the `Decimal` entry's "unlike the four before it on this page" is positional and counted entries that no longer precede it, so it now reads "unlike the two before it on this page, which are the SQL Server device's own bar the shared `Boolean` rendering the second of them names" - and its `pages.tsv` key changed from `4a0702e64f41` to `c3828e37dbcc` with the text. The other two kept their keys. The parent's opening paragraph lost "a value rendered as text the engine does not render" as one of its subjects, gained "a position outside a value that the engine clamps and the database refused" in its place, and links the new sibling. Both indexes list the child under its parent.

This ticket's own entry then went on the parent, one entry covering both devices. Its `Look for` cell is `` `SubString(` ``, `` `Insert(` ``, `` `Remove(` `` plus the device the table variable in the expression is held in, since nothing in the D4 distinguishes a call over a device column - and the two server error messages, which is how a site that met this will remember it.

**Worth a reviewer's judgement:** the parent now has 383 words of headroom, which is less than one entry of that page's average size, so the next ticket owing it an entry has to cut again. Two clauses were trimmed out of this ticket's entry to buy some of that - how the clamp is spelled in SQL, and that the dormant `IString` block was left alone - on the grounds that neither is something an application holder can act on and both are said at the code site. A reviewer who thinks the cut should have been bigger, or drawn elsewhere, is reading the same page I was.

## Tripwires parked at the site

Two, both `NOTE:` comments at the changed maps, neither filed as a ticket:

- **The clamp repeats its operand.** It names `{1}` twice and the two concatenations name `{0}` twice and `{1}` four times, so what a device emits for one of these calls over a nested expression contains that expression several times over. Fine at the sizes anything here produces - the emitted SQL was read for every case measured - and no map in this family is reached through an index either way. If an application is ever found pushing a large nested expression through one of the three, the shape to reach for is a scalar subquery that names the position once, as the `PadLeft` and `PadRight` maps in the same file already do.
- **The SQL Server `Insert` map inherits the 4,000-character concatenation cap** described under *What was measured* above, which `STUFF` had too. At the `Insert` map, with the measurement and the escape (cast to `nvarchar(max)`, which gives up being able to use the result as an index key).

## Deliberately out of scope

- **`IsUpper` and `IsLower`.** The engine does *not* clamp for these two - `StringIsUpperNode` and `StringIsLowerNode` answer `false` outright for an index outside the value - so this clamp is the wrong correction for them. Their divergences are `tickets/backlog/bug-a-sql-device-case-test-disagrees-with-the-engine` and `tickets/backlog/bug-a-device-boolean-map-answers-false-over-a-nil-value`. All four maps untouched.
- **The `System.IString` block** of the SQL Server catalog, which carries the same three maps. It is inside a block comment and `System.IString` does not exist, so nothing can reach it; whatever restores the type has the whole block to settle, which is the convention the existing `CompareText(IString, IString)` comment set. One sentence beside the changed `System.String` maps says so, so the two blocks do not look inconsistent for no reason. The PostgreSQL catalog has no `IString` block at all.
- **A negative *length*.** `Remove(v, 2, -1)` raises in the engine (.NET's `String.Remove` refuses) and answers `abbcdef` on the device. That is the length argument, not the position, and nothing here changes it. Not filed - it is one line of knowledge for whoever meets it next, and no arm of this ticket establishes whether the engine's refusal or the device's answer is the specification.

## One figure in `AGENTS.md` is one off, and it is not this ticket's

`AGENTS.md` records the PostgreSQL device-coverage corpus as **166 fail** of 936 applicable (measured 2026-12-12), and today's run reports **167** (3 Type, 164 Operator). That is pre-existing: the same corpus case was run at `HEAD` (2b554ed9) in a throwaway worktree and reported the same 167, and the two runs' failing-case ID lists are **byte-identical**, so this change moved nothing in that corpus. The drift is one non-cascade operator failure against the triage that paragraph carries (104 transaction-cascade cases today, same as recorded, plus 60 other operator failures where it says 59), and naming which case it is means re-triaging those 60 - a job of its own, not this ticket's, and not fixable by editing the count alone because the paragraph's arithmetic (104 + 59 = 163) would stop adding up. Flagged rather than patched; a reviewer may reasonably decide it wants a `debt-` ticket.

## What a reviewer should look at hardest

- **The `Remove` map's two clamps are the same expression written twice**, once as a length for the left-hand `SubString` and once as an offset for the right-hand one. A reader could reasonably expect them to be able to differ; they cannot, both being the one clamped position, but the duplication is the thing most likely to be mis-edited later. The goldens pin the emitted SQL, which is the guard.
- **The two-argument `SubString` and `iIndexer` were deliberately left alone** on both devices, the ticket having measured that both already agree with the engine for a position outside the value: the two-argument `SubString` takes T-SQL's largest integer as its length and a start at or below zero yields the whole value, and `v[-1]` and `v[-5]` answer the empty string on both servers. Those two agreeing is the evidence that this was one missing rule rather than five unrelated oddities - but the claim is the fix stage's measurement, re-derivable from the goldens and worth one `psql`/`sqlcmd` line if a reviewer wants it first-hand.
- **Whether a migration note should carry the `IString` sentence after all.** It was trimmed from the entry for word room. The argument for keeping it out is that no application can reach a type that does not exist; the argument for putting it back is that a reader greping for `Insert(` in a catalog script would find those lines unchanged and wonder.
