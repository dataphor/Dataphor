description: For a table held in a PostgreSQL database, Dataphor answers "does this text begin with that text" and "does this text end with that text" wrongly in three cases - when the text looked for is empty, when it appears more than once in the value, and, saying yes where the answer is no, when it is one character longer than the value.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql, docs/migration-notes/devices-and-connections/the-postgresql-device.md
difficulty: medium
repro: verified
----
## The two lines that are wrong

`libraries/PGSQLDevice/Source/SystemCatalog.d4` lines 874 and 875 translate the two operators that ask whether one piece of text is at the start or the end of another. Both do arithmetic over the position at which the pattern is found:

```
System.StartsWith(System.String, System.String)
  case when (char_length({{1}}) <> 0 and position({{1}} in {{0}}) = 1) then 1 else 0 end
System.EndsWith(System.String, System.String)
  case when (char_length({{1}}) <> 0 and position({{1}} in {{0}}) = char_length({{0}}) - char_length({{1}}) + 1) then 1 else 0 end
```

The engine's own answer is .NET's: `StringStartsWith` and `StringEndsWith` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs` are `String.StartsWith` and `String.EndsWith` with no comparison argument, so the engine's answer is the specification and the maps are what change.

Nothing here is about counting characters. `char_length` counts characters correctly on this server, and PostgreSQL compares `text` and `character varying` values without padding either side with blanks - so the trick the SQL Server device needed for the same fix, appending a character to both sides of the comparison, is not needed here. All three wrong answers come from the arithmetic.

## The three wrong answers, measured

Measured 2026-12-13 against PostgreSQL 16.2, running each map's SQL exactly as the tag above emits it, beside the prefix/suffix test proposed below and beside the engine's own answer for the same value and pattern (.NET `String.StartsWith`/`EndsWith` under the `en-US` culture the suite runs in). The eleven rows are the ones `LiveDeviceTest.CharacterCountRows` uses for the same operators on the SQL Server device.

| value | pattern | engine | `EndsWith` today | `StartsWith` today | prefix/suffix test |
|---|---|---|---|---|---|
| `Alphora` | `ora` / `Alp` | true | true | true | true |
| `I am your father` | `father` / `I am` | true | true | true | true |
| `A_B` | `_B` / `A_` | true | true | true | true |
| *(empty)* | *(empty)* | true | **false** | **false** | true |
| `Four` | `Four` | true | true | true | true |
| `ab ` | `' '` / `a` | true | true | true | true |
| *(two characters outside Latin-1, a blank, one accented)* | last / first character | true | true | true | true |
| `abcabc` | `abc` | true | **false** (`EndsWith`) | true | true |
| `ab` | `ab ` | false | **true** (`EndsWith`) | false | false |
| `a b` | `' b'` / `'a '` | true | true | true | true |
| `xyz` | *(empty)* | true | **false** | **false** | true |

Three distinct defects are in that table.

**An empty pattern answers false, where the engine answers true.** Both operators, over an empty value and a non-empty one. Every piece of text begins and ends with nothing, which is what `String.StartsWith("")` says.

The `char_length({{1}}) <> 0` guard is what causes it, and it is worth knowing that the guard protects nothing. PostgreSQL's `position('' in 'abc')` answers **1**, not 0 (measured; it is `strpos`, which answers 1 for an empty needle), so `StartsWith` without the guard would already have been right. `EndsWith` is wrong for an empty pattern with the guard or without it - without it the comparison becomes `1 = char_length({{0}}) + 1`, false for every non-empty value - so the guard is not load-bearing for either operator and goes with the rewrite.

**`EndsWith` asks where the pattern is *first* found, so a pattern that repeats answers false.** `position` reports the first occurrence and the right-hand side is where the *last* occurrence would start, so the two agree only when there is exactly one occurrence. `EndsWith('abcabc', 'abc')` is false on this device and true in the engine.

**`EndsWith` answers *true* for any pattern one character longer than the value, found or not.** This one the fix ticket did not name and it is the most ordinary of the three. `position` answers 0 when the pattern is not in the value, and the right-hand side `char_length({{0}}) - char_length({{1}}) + 1` is *also* 0 exactly when the pattern is one character longer than the value - so the two agree and the map says yes. Measured over the value `ab`: `EndsWith('ab', 'xyz')`, `EndsWith('ab', 'zzz')` and `EndsWith('ab', 'abc')` all answer **true**, where the engine answers false; a pattern two characters longer or one character shorter answers false correctly. Nothing about that needs an empty string or a repeat - "does this twenty-character name end with this twenty-one-character string" reaches it - and `StartsWith` has no counterpart, its right-hand side being the constant 1.

Row 9 of the table above is this third defect, not the blank-padding case it is in the SQL Server fixture for. That matters to the test below: the fix ticket said the two rows that exist for T-SQL's blank-padded comparison "have nothing to prove here", which is true of row 6 and false of row 9.

## The fix

A suffix and a prefix test rather than arithmetic over a found position, which is also how the same two maps were corrected on the SQL Server device (`bug-mssql-device-counts-bytes-where-d4-counts-characters`, and see the comment block above those two lines in `libraries/MSSQLDevice/Source/SystemCatalog.d4`):

```
System.StartsWith(System.String, System.String)
  case when left({{0}}, char_length({{1}})) = {{1}} then 1 else 0 end
System.EndsWith(System.String, System.String)
  case when right({{0}}, char_length({{1}})) = {{1}} then 1 else 0 end
```

The empty pattern needs no case of its own, because `left(x, 0)` and `right(x, 0)` are both the empty string (measured). `left` and `right` have existed since PostgreSQL 9.1 and the supported minimum for this device is 14 ([docs/architecture/devices/postgresql-device.md](../../docs/architecture/devices/postgresql-device.md)), so no version arm is needed. Both comparisons are still the column's collation's, so whether they ignore case is unchanged - see *What not to conclude* below.

Four things were measured about this shape, so that the implementation does not have to re-derive them:

- It agrees with the engine on all eleven rows of the table above, for both operators.
- It agrees with the *current* maps on every row of the four device-coverage corpus checks over these operators - 195 and 196 (`System.EndsWith`) and 749 and 750 (`System.StartsWith`), in `tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4`. None of those checks uses an empty pattern, a repeated pattern or a pattern one character longer than the value, so all four pass today and keep passing; no recorded corpus expectation moves.
- A `character varying(n)` column behaves identically to `text` for both maps, which is what a D4 `String` column is on this device (`PostgreSQLString`, and `Storage.Length` defaults to 20).
- A column that asks for `char(n)` storage by name, with `Storage.NativeDomainName`, is the one exception, and it is not a divergence this fix introduces. `char(n)` is blank-padded and `char_length` strips the padding, so a pattern that is the value plus a trailing blank compares equal there - but such a column cannot hold the trailing blank in the first place, so the engine over the *stored* value answers the same thing. This is the reason the test below wants one `String` column rather than the two the SQL Server fixture has: a second column would compare the engine's answer about a literal with the device's answer about a different value, which is what that fixture's own row-7 note warns against.

## The test this owes, which is the greater part of the work

`LivePGSQLDeviceTest` has no sibling of `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns`, which is why these three defects were found by reading SQL rather than by a test. Give it one, over the whole family of maps whose translation measures a value rather than only over these two: that is what catches this class on this device after future edits.

The expectation-reading pattern transfers unchanged, and the probe itself is already shared - `DeviceMapComparison.CompareWithTheEngine` in `tests/DAE.Server.Tests/DeviceMapComparison.cs`, which the rendering case in this same fixture uses. Use it rather than an inline loop: it records a map the server refuses instead of letting the first refusal end the case.

What the new case should ask, and why each part:

- **The operators**: `Length`, the four `PadLeft`/`PadRight` signatures at a width wider than every value and the two at a width narrower than most, `EndsWith`, `StartsWith`, `LastIndexOf` and `LastPos`. That is exactly the set `tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql` pins as pushed into the server for this device, and the pair is the guard rather than either half: the golden says the device really does push these down, and this case says what it pushes answers what the engine answers. Without the golden a device that quietly left one to the engine would pass here against itself.
- **Not `IndexOf` or `Pos`**: this device maps neither (both lines are commented out in its `SystemCatalog.d4`, and the shared golden corpus is why the SQL Server case says the golden cannot carry them).
- **Not `SubString`, `Insert` or `Remove`**: this device does map all three, and they have a defect of their own that `bug-a-device-text-position-outside-the-value-answers-wrongly` owns - the engine clamps a position to the value and these maps do not. Rows with a non-negative position would pass here and prove nothing. That ticket's PostgreSQL arm should add those operators and the rows that reach them to *this* case rather than build a second one, so keep the row list and the expression list as named static members the way `LiveDeviceTest` does.
- **One `String` column**, for the reason measured above. There is no `NeedsUnicode` row either: the database is UTF-8 and the row of non-Latin-1 characters goes in the one column like every other.
- **The rows**: all eleven of the table above. Rows 4, 8, 9 and 11 are the three defects' reproductions and each is load-bearing - 4 and 11 for the empty pattern over an empty and a non-empty value, 8 for the repeat, 9 for the pattern one character longer than the value. The other seven are the family's ordinary cases and are what make the case a guard over `Length`, the pads, `LastIndexOf` and `LastPos` rather than a two-operator reproduction.

A PostgreSQL server is reachable on this machine without Docker - `initdb` a throwaway trust-auth cluster from `C:\Program Files\PostgreSQL\16\bin` on a spare port and point `DATAPHOR_TEST_PGSQL` at it; the whole live fixture takes about 11 s. Run the new case before and after the catalog change and put both numbers in the handoff.

## The golden, the migration note and one thing not to touch

**The golden changes and must be regenerated, not edited.** `tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql` holds the SQL these two maps emit, so the fix changes it. Regenerate with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` over `PGSQLDeviceTranslationGoldenTests` - an update run always fails on purpose so it cannot be mistaken for a passing one - and read the difference line by line before committing it. It should show the two `case when ... position(...) ...` expressions replaced by `left`/`right` comparisons and nothing else. No other PostgreSQL golden mentions either operator (checked).

**The migration note goes on the PostgreSQL device's page.** `docs/migration-notes/devices-and-connections/the-postgresql-device.md` is where this device's other operator-map corrections are recorded - the `Time` comparison, the text renderings, the `Guid` conversions and `CompareText` - and it has about 1,250 words of headroom under the 4,000-word cap (2,747 words measured 2026-12-13). Do **not** put it on `operators-pushed-into-a-device.md`: that page is at 3,910 words and an entry the size of the SQL Server one would push it over the cap and owe a split. The `Look for` cell is `EndsWith(` and `StartsWith(`, and the `What to do` cell has to say what every entry about a device's maps says: operator maps are catalog data under the device's `DAE.Registered` tag, so a catalog built before this change keeps the old maps and the new answers arrive with a catalog rebuild or with dropping and re-creating the device. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` after adding it.

**Do not touch the SQL Server device.** Its two maps were already corrected and the comment block above them explains why they are shaped the way they are; nothing here applies to them.

## What not to conclude

The case-sensitivity of these two operators is **not** this ticket. Whether a comparison a device pushes into a server owes the engine's answer about case is the open question of `tickets/blocked/device-pushdown-comparison-and-order-semantics`, which names `StartsWith` and `EndsWith` among its evidence on both devices. The three defects above are wrong under every collation and need no ruling, and the fix keeps the comparison exactly as case-sensitive as `position` was.

Nil propagation is not this ticket either, and the fix neither helps nor hurts it. Both the current maps and the proposed ones answer 0 - D4 `false` - where either argument is nil and the engine answers nil (measured; the engine's nodes return null for a nil argument, `NILPROPOGATION` being defined in `src/engine/DAE/DAE.csproj`). That is the shape of every boolean-returning `case when ... then 1 else 0 end` map on both SQL devices, not something these two lines introduce, and `bug-a-device-boolean-map-answers-false-over-a-nil-value` in `tickets/backlog` carries it. Do not add a nil row to the new test case here: it would fail for that defect rather than this one.

## TODO

- Rewrite the `System.StartsWith(System.String, System.String)` and `System.EndsWith(System.String, System.String)` translation tags in `libraries/PGSQLDevice/Source/SystemCatalog.d4` (lines 874 and 875) as the prefix and suffix tests above. Preserve the file's tabs, CRLF line endings and byte-order-mark state.
- Put a comment above the two lines saying what the shape is for, the way the SQL Server device's pair carries one: that `position` reports the first occurrence so no arithmetic over it can answer a repeat; that a pattern one character longer than the value made the old right-hand side 0 and so answered true; that `left(x, 0)` and `right(x, 0)` remove the need for an empty-pattern guard; that PostgreSQL does not blank-pad these comparisons, so this device needs no appended character where the SQL Server device does; and that the collation question is `tickets/blocked/device-pushdown-comparison-and-order-semantics`.
- Add the live comparison case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, over the operator set, the single `String` column and the eleven rows described above, through `DeviceMapComparison.CompareWithTheEngine`. Keep the rows and the expression list as named static members so the sibling position-clamping ticket can add to them. Say in its remarks what it is the reproduction of, why each expectation is read from the engine rather than written in C#, why the golden is the other half of the guard, and why there is one column rather than two.
- Stand up a throwaway PostgreSQL cluster, run the new case with `DATAPHOR_TEST_PGSQL` pointing at it before the catalog change and after it, and record both results in the handoff. Stop the cluster before handing off.
- Regenerate `tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql` with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read the difference before committing it.
- Add the migration-notes entry to `docs/migration-notes/devices-and-connections/the-postgresql-device.md`, then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`) and run the targeted tests: the new case and the rest of `LivePGSQLDeviceTest` by name, `PGSQLDeviceTranslationGoldenTests`, and the device-coverage corpus case of `LivePGSQLDeviceTest` that carries corpus checks 195, 196, 749 and 750. Name the filters used in the handoff.
