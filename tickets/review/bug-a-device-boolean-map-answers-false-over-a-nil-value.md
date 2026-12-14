description: A yes/no question Dataphor asks about a column held in a SQL database used to come back as "no" when the column held nothing at all, where Dataphor itself answers "no answer"; the worst of it was a filter that found none of the rows whose column was empty. This is the fix, ready for review.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.sql, libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/MSSQL/, tests/goldens/devices/PGSQL/, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, docs/migration-notes/devices-and-connections/values-rendered-as-text.md, docs/migration-notes/devices-and-connections/the-postgresql-device.md
difficulty: hard
----
## What was wrong, in one sentence

D4 has three truth values and a SQL device had two: a SQL condition over a null is neither true nor false, and every place a device read a condition back as a *value* used `case when <condition> then 1 else 0 end`, so unknown fell to the `else` and reached the engine as D4 `false`.

The worst arm was a restriction. Over a table held in a SQL device with a column `Flag : Boolean { nil }` and a row whose `Flag` is absent, `where IsNil(Flag)` reached the server as `case when (col = 1) then 1 else 0 end is null` - which is `0 is null`, never true - so the query found **no rows** where the engine finds every one of them. Measured directly on both servers on 2026-12-14, as two `case` shapes side by side over a three-row table (`flag` 1, 0 and null):

| form | rows found, PostgreSQL 16.2 | rows found, SQL Server (LocalDB) |
|---|---|---|
| `case when (flag = 1) then 1 else 0 end is null` | 0 | 0 |
| `case when (flag = 1) then 1 when not (flag = 1) then 0 else null end is null` | 1 | 1 |

## What changed

**One conversion, in one place.** `SQLDevice.ConditionAsValue(SQLDevicePlan, Expression)` is new, `protected virtual`, and is what the three sites in `SQLDevice.cs` now call: the whole-statement wrap in `InternalPrepare`, `TranslateExtractColumnNode`'s sub-select path, and `TranslateExpression`'s general wrap. It emits the three-armed form, and the condition is translated once and referenced twice so that no second parameter is allocated and nothing is translated again - the text duplicates, the work does not.

**A second method decides whether the third arm is needed.** `SQLDevice.ConditionIsNeverUnknown(Expression)`, also `protected virtual`, answers true for `exists`, `is null`, `is not null` and `not` of one of those, and false for everything else. This is **not in the ticket** and is the change most worth reviewing; the reasoning is in *Two decisions the ticket did not make* below.

**`SQLBooleanToString` got the same three arms in a different shape**, so that the text of an absent Boolean is nothing rather than `true`.

**Eighteen translation strings carry a nil guard** as a new first `when` arm - eleven in `libraries/PGSQLDevice/Source/SystemCatalog.d4` and seven in `libraries/MSSQLDevice/Source/SystemCatalog.d4` - because a map that answers 1 or 0 of its own has already flattened the unknown before the shared layer sees anything. All eighteen were read after the scripted edit.

**One defect met along the way, fixed here with its reproduction.** `DAE_Reverse` in `libraries/PGSQLDevice/Source/SystemCatalog.sql` - which `LastIndexOf` and `LastPos` both call - walks the argument's length down to 1 in a loop whose exit test is `LPos < 1`. `Length(null)` is null, so over an absent value the test was never true and the loop ran until the command timed out: one PostgreSQL backend spinning per row, surfacing to the application as *Exceptions occurred while executing SQL command* about a minute later. It is `STRICT` now. It is the only looping function in that script (`grep -n LOOP` finds one pair).

## Two decisions the ticket did not make

**The `IsNilable` gate the ticket floated is unsound, and was dropped.** `StackColumnReferenceNode.DetermineCharacteristics` (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:2284`) sets `IsNilable = false` unconditionally, with the original line commented out and a TODO saying the infrastructure to infer nilability through columns does not exist; `PlanNode`'s own default has the flag clear as well. So a reference to a nilable column - the exact shape this defect is about - claims it cannot be nil, and the gate would have been wrong in the unsafe direction at the one site that matters. The ticket said to drop it in that case, and it is dropped.

**A different gate was needed, for a reason the ticket did not measure.** With the three-arm form applied unconditionally, three goldens moved that should not have: `DML.Insert`, `DML.Insert.ImposedKey` and `Table.CreateFromKeylessWithRow` on both devices. The key check in front of every insert into a device-held table reads `not exists (<a locking select of the row>)` as a value, so the third arm sent that whole `select ... for update` subquery to the server **twice**, on a hot write path, for an answer `exists` can never give. `ConditionIsNeverUnknown` is the answer: it reads the SQL that was built rather than the plan that built it, and defaults to "can be unknown", so being wrong costs an arm rather than a nil. With it in place those three goldens do not move at all.

What a reviewer should push on: whether the four shapes are the right set and whether the default is really safe. `and` and `or` over two never-unknown operands would be sound too and are deliberately left out (nothing measured needs them). The remarks on both methods carry this reasoning.

**`SQLBooleanToString` asks its argument as a condition, not as a value.** The ticket said "the same treatment in its own shape". Keeping its old value-position shape would have nested the now-three-armed value form under both of its own arms and written the condition four times for one answer; asking `TranslateExpression(..., true)` gives the condition directly, which makes the emitted text shorter than before rather than longer. The golden shows the result.

## What to test, and what each test is for

Build first: `dotnet build Dataphor.slnx`.

| Added or changed | What it verifies |
|---|---|
| `Query.Restrict.Nil.Boolean` in `DeviceTranslationGoldenTests`, with its two goldens | That the restriction really is pushed into the server, and that the `where` clause carries the third arm. Needs no database server. `Table.AllTypes`' `Flag` column is declared `{ nil }` for it, which is why that golden now says `integer null` |
| `ARestrictionOverANilableBooleanColumnFindsWhatTheEngineFinds`, in both live device fixtures | The reproduction: `Count((T where IsNil(Flag)) over { ID })` over a device-held table beside the same question over the same three rows written as a table literal, which the engine answers. Both directions are asked, so a conversion that answered nil for every row fails the second |
| Row 12 (the absent value) in `CharacterCountRows`, in both live device fixtures | The operator half: every map in those lists read over an argument the engine answers nil for. `EndsWith` and `StartsWith` are the two guarded maps the list reaches; `LastIndexOf` and `LastPos` are what met the `DAE_Reverse` hang |
| `allowNil` on `DeviceMapComparison.CompareWithTheEngine` (new parameter, off by default) | Not a test: nil has no native value, so without it row 12 reads as a device refusal. Off by default on purpose - where neither side can legitimately answer nil, two nils are more likely a probe asking the wrong thing |

No unit test for either new method: the goldens pin the text they emit and the live cases pin the answers. The two-arm/three-arm choice is visible in the goldens as well - the insert goldens are the two-arm form and `Query.Restrict.Nil.Boolean` the three-arm one.

### What was run, and with which filters

A PostgreSQL 16.2 cluster was started from the installed binaries on port 15432 and stopped again; LocalDB supplied the SQL Server. All green.

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~SQLTextEmitterTest|Name=NilLibrary|Name=TableLibrary|Name=TestProject|Name=_3VLProofs"
    -> Passed! 69 of 69, 31 s
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=True' \
  dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~LiveDeviceTest"
    -> Passed! 31 passed, 2 "skipped", 3 m 37 s
python tools/docs-size-check/check_size.py           -> 0 over the limit
python tools/docs-migration-notes/check_notes.py     -> 356 entries on 35 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes -> 9 tests OK
python tools/docs-link-check/check_links.py          -> 4311 links, 0 errors
```

The two "skipped" are `TheDeviceCoverageCorpusRunsAgainstTheServer` on each device, which reports its known-failure roll-up through `Assert.Warn`; both ran (1 m 46 s and 1 m 17 s) and **matched their recorded failure families exactly**, which is the broad regression check for this change - the corpus's 1,062 switched-on cases include the Boolean operators, and not one case moved. The same two fixtures were run as a baseline before the test cases were added and gave the same result (29 passed then, 31 now).

## Known gaps and things parked

- **No before-state run of the new live cases at HEAD.** The before/after rests on the golden diff (which shows the old two-arm text character for character) and on the direct two-statement measurement at the top of this ticket, not on a HEAD worktree build. If review wants the stronger proof, `git worktree` at `33e3704a`, build `libraries/SQLDevice/Source/DAE.Device.SQL.csproj`, and drop the one assembly into a copied `Libraries` folder.
- **`operators-pushed-into-a-device.md` is at 3,974 words of its 4,000-word cap** after this ticket's entry (measured with `check_size.py --limit 1`). The next entry destined for that page has to split it first. The two sibling tickets that were counting on finding room - `bug-a-sql-device-case-test-disagrees-with-the-engine` - have been told so, in an appended section.
- **The round trip for the eighteen guarded maps**, parked as a `NOTE:` at `libraries/SQLDevice/Source/SQLDevice.cs` beside the truth-context wrap for a non-truth-valued operator: a map that answers a value is read back as a condition (`= 1`) and then as a value again, so its own text is written twice in a select-list column. Correct, and only text. The shape that removes it is the alternative the ticket weighed and did not take - let a map declare that its translation yields a condition - and it is a `debt-` ticket when the size of a generated statement matters.
- **`SQLNot`'s non-truth-context arm is the same two-armed flattening**, parked as a `NOTE:` at its site. It is left as it is because nothing measured reaches it: every caller that translates a Boolean-valued node enters truth context before `Translate`, including for a `not` in a select-list column (measured through `D4ToSQL` with `AllTypes add { not(Flag) N }`). The NOTE says what the fix is if a path to it ever appears.
- **`SQLIsNull` still refuses `IsNil` over a Boolean-valued expression** that is not a stack or stack-column reference, with a message saying there is no SQL equivalent. After this change there is one. Lifting the refusal would push more plans into devices and was not measured, so nothing was touched; a reviewer may think it worth a `debt-` ticket.
- **Two figures in `AGENTS.md` were already stale** before this ticket - the live device fixtures' case counts, by one on the SQL Server side and two on the PostgreSQL side - and are re-measured and corrected along with the translation corpus count (43 to 44 cases).

## What a reviewer should read, in order

- `libraries/SQLDevice/Source/SQLDevice.cs` - the two new methods and their remarks, and the three call sites.
- The six moved goldens and the two new ones. `Table.AllTypes` moves because the corpus column is now nilable; `Query.Extend.Time`'s `TB` column is `SQLBooleanToString`; `Query.Extend.OperatorTranslation`'s `Ends` and `Starts` are a guarded map inside the three-arm wrap, and are where the round trip above is visible.
- The eighteen translation strings, as texts rather than as a diff.
- `libraries/PGSQLDevice/Source/SystemCatalog.sql` - whether `STRICT` is the right answer for `DAE_Reverse` and whether a `create or replace` really carries it to a database the device has already run against.
