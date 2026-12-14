description: A yes/no question Dataphor asks about a column held in a SQL database used to come back as "no" when the column held nothing at all, where Dataphor itself answers "no answer"; the worst of it was a filter that found none of the rows whose column was empty. Fixed, reviewed and landed.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.sql, libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/MSSQL/, tests/goldens/devices/PGSQL/, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, docs/migration-notes/devices-and-connections/values-rendered-as-text.md, docs/migration-notes/devices-and-connections/the-postgresql-device.md
----
## What was wrong

D4 has three truth values and a SQL device had two. A SQL condition over a null is neither true nor false, and every place a device read a condition back as a *value* used `case when <condition> then 1 else 0 end`, so unknown fell to the `else` and reached the engine as D4 `false`.

The worst arm was a restriction. Over a table held in a SQL device with a column `Flag : Boolean { nil }` and a row whose `Flag` is absent, `where IsNil(Flag)` reached the server as `case when (col = 1) then 1 else 0 end is null` - which is `0 is null`, never true - so the query found **no rows** where the engine finds every one of them.

## What landed

Implemented in `ticket(implement): bug-a-device-boolean-map-answers-false-over-a-nil-value`:

- **One conversion in one place.** `SQLDevice.ConditionAsValue(SQLDevicePlan, Expression)` is new, `protected virtual`, and emits the three-armed form `case when <c> then 1 when not (<c>) then 0 else null end`. The condition is translated once and referenced twice, so the text duplicates but no second parameter is allocated and nothing is translated again.
- **`SQLDevice.ConditionIsNeverUnknown(Expression)`** decides whether the third arm is needed, answering true for `exists`, `is null`, `is not null` and `not` of one of those. Without it the key check in front of every insert - `not exists (<a locking select of the row>)` - would send that whole subquery to the server twice for an answer `exists` cannot give; with it, the three insert goldens do not move.
- **`SQLBooleanToString` got the same three arms in its own shape**, asking its argument as a condition rather than as a value, so the text of an absent Boolean is nothing rather than `true`.
- **Eighteen translation strings carried a nil guard** as a new first `when` arm, because a map that answers 1 or 0 of its own has already flattened the unknown before the shared layer sees anything.
- **`DAE_Reverse` in the PostgreSQL device's support script is `STRICT`.** Its loop exits on `LPos < 1`, and `Length(null)` is null, so over an absent value the test was never true and one backend spun per row until the command timed out. `LastIndexOf` and `LastPos` both call it.
- Tests: `Query.Restrict.Nil.Boolean` with a golden on each device; `ARestrictionOverANilableBooleanColumnFindsWhatTheEngineFinds` in both live fixtures; the absent-value row (12) of the character-counting comparison in both live fixtures; `allowNil` on `DeviceMapComparison.CompareWithTheEngine`.
- Migration-note entries on three pages, and the live-fixture and translation-corpus case counts in `AGENTS.md` re-measured.

## Review findings

The implement-stage diff was read before its handoff. Four findings, three of them fixed in this pass and one filed; two concerns parked as `NOTE:` tripwires. Build green, and the test set below green.

### Fixed in this pass

**Three SQL Server maps of the same class were left unguarded, and they answer `true` rather than `false`.** `System.IsDigit(String)`, `System.IsLetter(String)` and `System.IsLetterOrDigit(String)` in `libraries/MSSQLDevice/Source/SystemCatalog.d4` are written the other way round from their siblings - `case when {0} like '%[^0-9]%' then 0 else 1 end` - so an absent value fell to the `else` and came back as D4 **true**. All three PostgreSQL counterparts were guarded by the implement stage; these three were not, and no test asks any of them about an absent value. Measured against SQL Server (LocalDB) on 2026-12-14, as the two `case` forms side by side over a null parameter: the old form answers `1`, the new form answers `NULL`, and a present value still answers `1`. Each now carries `case when ({0}) is null then null when ...` ahead of its own condition, which takes the guarded count to twenty-one - eleven on the PostgreSQL device and ten on the SQL Server device. The entry on `operators-pushed-into-a-device.md` is corrected to that count and names the inverted three.

**`TranslateExtractColumnNode`'s value-context arm converted a value as though it were a condition.** The handoff names this as one of the three sites that "read a condition as a value", and it is not one: what stands there is a scalar sub-select of the column as the device stores it - 1, 0 or null - which in a value position already *is* the value. Reading it as a condition emits `case when (select "Flag" from ...) then 1 ...`, which asks either server for a truth value where an integer stands and which neither accepts. The same `if` already had the answer in its other branch, where truth context adds `= 1` to make a condition of the value; the value branch needs no conversion at all, and now does none. Nothing measured reaches it - a Boolean plan node enters truth context before `Translate` at every entry point, the whole-statement wrap in `InternalPrepare` and `TranslateExpression` both, which is why the wrong form never surfaced as a failed query and why no golden moved when it went. A `NOTE:` at the site records that, and the arm was appended to `feat-pgsql-device-native-boolean-columns`, whose seam list had this site in the wrong half.

**The `ToString(Boolean)` migration-note entry told applications to rebuild their catalog, and they must not wait for one.** `SQLDevice.SQLBooleanToString` is a registered *class*: the catalog holds its name and the SQL comes from the code, so a catalog built before this change picks the new text up at the next server start with nothing to re-create. The entry said the opposite, copied from the sibling entry about the translation strings, where it is true. Corrected on `values-rendered-as-text.md`. The `operators-pushed-into-a-device.md` entry's own catalog paragraph was checked and is right as it stands.

**One more wording fix on `operators-pushed-into-a-device.md`:** its "what to do" cell said a restriction "returns rows it used to miss", which is the `IsNil` arm only. The guards also *lose* rows - `where not(StartsWith(Name, "A"))` used to let through a row whose `Name` is absent, because `not(0 = 1)` is true where `not(unknown)` is not - and an application reading only the first direction would not go looking for a report that got shorter. Both directions are named now. The page is at 3,999 words of its 4,000-word cap after these edits (measured with `check_size.py --limit 1`); the appended note in `bug-a-sql-device-case-test-disagrees-with-the-engine` carries the new figure, which leaves that ticket no room at all rather than the 26 words it was told about.

**A coverage claim handed to a sibling ticket was wrong.** The implement stage told `bug-a-sql-device-case-test-disagrees-with-the-engine` that row 12 of the character-counting case would catch a rewrite of `IsUpper`/`IsLower` that dropped the guard. It would not: that case's expression list reaches `EndsWith` and `StartsWith` and never those two, and the device-coverage corpus asks neither over a nil. The appended section now says so plainly and points at the cheap net.

### Filed

**`debt-nothing-checks-a-device-answer-about-an-empty-value`** (`backlog/`). The three missed maps are the evidence for the general point: of the twenty-one pieces of SQL that answer 1 or 0 of their own, exactly two are ever asked about an absent value by any test, and the implement stage read all eighteen it edited and still left three wrong. The net is one row - every such operator, over a value that is absent, device answer against engine answer - which over nil raises none of the letter-case questions `tickets/blocked/device-pushdown-comparison-and-order-semantics` owns. Filed as the general test rather than as three more point cases, and the three instances are fixed above rather than left as its reproduction.

### Parked as tripwires, not tickets

**`in` sends its subquery twice in a value position.** `SQLIn` builds `<value> in (<subquery>)`, which can be unknown and so takes three arms, writing - and running - the subquery twice. It is exactly the hazard `ConditionIsNeverUnknown`'s `exists` arm exists to avoid, caught there only because a key check meets it on every insert. `in` is reached only in a select-list column or an argument, never in a restriction, and nothing measured puts it there. Recorded in that method's remarks with the condition that would make it work and the shape of the answer, which is not a fourth case here.

**The round trip for the twenty-one guarded maps**, parked by the implement stage at the truth-context wrap in `SQLDevice.cs`: a map that answers a value is read back as a condition (`= 1`) and then as a value again, so its own text is written twice in a select-list column. Checked and left: it is correct, it is only text, and `Query.Extend.OperatorTranslation`'s `Ends` and `Starts` columns show the result. The shape that removes it is the alternative the ticket weighed and did not take.

### Checked and found nothing

- **The three remaining `ConditionAsValue` call sites.** `InternalPrepare`'s whole-statement wrap and `TranslateExpression`'s general wrap both enter truth context before translating, so what they hand in really is a condition. Only the fourth site was wrong, above.
- **`ConditionIsNeverUnknown`'s four shapes.** `iExists`, `iIsNull`, `iIsNotNull` and `iNot` are the instruction strings the SQL tree and emitter actually use (`src/engine/DAE/Language.SQL/Emitter.cs`, `SQLOperators.cs`), and the default answer of false is the safe direction: a condition wrongly called unknown-capable costs an arm, the reverse loses a nil. `and`/`or` are soundly omitted.
- **The parameter marker now appearing twice in a statement.** Both shipped devices name parameters `@P1` and bind them by name, and the parameter is allocated once however many times its marker is written. `ODBCConnection` binds positionally, but no device uses it and it already could not work with `@`-named markers, so nothing in the duplication is new for it.
- **Whether `STRICT` reaches a database the device has already run against.** `PostgreSQLDevice.InitializeDatabase` runs `EnsureOperators` at every device start and re-executes the whole support script, and `CREATE OR REPLACE FUNCTION` resets attributes it is not given, so it does - which is what the entry on `the-postgresql-device.md` promises. `DAE_Reverse` is still the script's only looping function.
- **All twenty-one translation strings, read as texts.** Beyond the three above, the guards are in the right position (ahead of the map's own condition, so a null short-circuits before the comparison), test every argument, and in the three single-argument PostgreSQL maps correctly test only the one.
- **The new and changed tests.** They earn their place: the two new goldens pin the third arm and that the restriction is pushed down at all, the live case asks both directions so that a conversion answering nil for every row fails it, and row 12 pays for itself across the whole expression list. `allowNil` defaults off, which is right - where neither side can legitimately answer nil, two nils are a probe asking the wrong thing. Nothing was cut.
- **The figures in `AGENTS.md`.** Re-measured: 44 translation cases and 44 goldens per device, 12 `[Test]` cases in `LiveDeviceTest`, 21 in `LivePGSQLDeviceTest` - all as written, and the enumerations in both bullets count out to the totals they claim.
- **Source hygiene.** CRLF and no byte-order mark preserved in both files edited; no file reformatted. `SQLDevice.cs` is 6,247 lines, which is the port's own shape and not this ticket's doing - it added about 110 - so no split was attempted.
- **Two things noticed and deliberately left alone.** `StackColumnReferenceNode.DetermineCharacteristics` carries a dead local (`var column =` falling into the next assignment, `ImperativeNodes.cs:2284`), untouched since 2011 and in no part of this diff; and `SQLIsNull` still refuses `IsNil` over a Boolean-valued expression that is not a stack or stack-column reference, which this change arguably makes liftable - unmeasured, so nothing was touched, as the handoff said.

### What was run

Build first, then one set, after the fixes above. PostgreSQL 16.2 from the installed binaries on port 15432, stopped again afterwards; LocalDB supplied the SQL Server.

```
dotnet build Dataphor.slnx                           -> 0 errors
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~SQLTextEmitterTest|Name=NilLibrary|Name=TableLibrary|Name=TestProject|Name=_3VLProofs"
    -> Passed! 69 of 69, 31 s   (no golden moved, which is the proof the fourth call site was unreachable)
DATAPHOR_TEST_PGSQL=... DATAPHOR_TEST_MSSQL=... dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~LiveDeviceTest"
    -> Passed! 31 passed, 2 "skipped", 3 m 27 s
python tools/docs-size-check/check_size.py           -> 65 files, 0 over the limit
python tools/docs-migration-notes/check_notes.py     -> 356 entries on 35 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes -> 9 tests OK
python tools/docs-link-check/check_links.py          -> 4311 links, 0 errors
```

The set is the implement stage's targeted one plus the ring the three edited SQL Server maps and the shared conversion would show up in, which is both live device fixtures. The two "skipped" are `TheDeviceCoverageCorpusRunsAgainstTheServer` on each device, reporting their known-failure roll-up through `Assert.Warn`; both ran, and the SQL Server one was re-read case by case afterwards because the three edited maps are corpus operators - **962 applicable, 899 succeeded, 63 failed, which is the recorded figure to the case**. Editing the migration-note entry changed its text and so its `pages.tsv` key, which was re-keyed (`3fdc4fd0448a` to `f37a902a5f47`).

Not run, and why: the suite's part commands. The diff touches no build or test infrastructure and nothing in the lexer, parser or compiler, so the wider run is CI's, which runs everything in Debug and Release on the push after this.

## Known gaps carried forward

- **No before-state run of the new live cases at HEAD.** The before/after rests on the golden diff, which shows the old two-arm text character for character, and on direct measurement against both servers - not on a HEAD worktree build. The review's own finding was measured that way, directly against SQL Server, rather than through a rebuilt assembly.
- **`operators-pushed-into-a-device.md` is at 3,999 words of 4,000.** The next entry destined for that page splits it first; `bug-a-sql-device-case-test-disagrees-with-the-engine` has been told so in an appended section.
- **`SQLNot`'s non-truth-context arm is the same two-armed flattening**, parked as a `NOTE:` at its site by the implement stage and left there: nothing measured reaches it, for the same reason the `TranslateExtractColumnNode` arm above was unreachable. If a path to either ever appears, both are reached by the same change.
- **`SQLIsNull` still refuses `IsNil` over a Boolean-valued expression** that is not a stack or stack-column reference. After this change there is a SQL equivalent; lifting the refusal would push more plans into devices and was not measured.
- **Nineteen of the twenty-one guarded maps have no test asking them about an absent value** - `debt-nothing-checks-a-device-answer-about-an-empty-value`.
