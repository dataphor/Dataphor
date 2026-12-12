description: The code that writes the SQL text a customer's database server runs was only ever checked by driving a whole SQL Server device, so the statements no device happens to build - update, delete, having, batches and a dozen smaller forms - had never been run by a test. A new fast test builds those statements directly and pins the exact text they come out as.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/SQLTextEmitterTest.cs, src/engine/DAE/Language.SQL/Emitter.cs, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs, docs/coverage-report.md
----
## What landed

One new NUnit fixture, `tests/DAE.Server.Tests/SQLTextEmitterTest.cs` (804 lines, 47 test cases: 41 `[Test]` and 6 `[TestCase]` arms), which builds SQL syntax trees by hand and asserts the text `SQLTextEmitter` writes for them. No server, no device, no catalog, no connection - the whole fixture runs in under 200 ms. Plus one `NOTE:` tripwire in the emitter, one stale comment corrected, and one paragraph in the coverage report.

Nothing an application, a deployment script or a custom C# extension could notice changed, so there is no migration note and no architecture page. The only change to shipped code is a four-line comment.

## The measurement

Measured with the coverage collector over the new fixture and the two device golden fixtures together (the command is below), before and after:

| File | Before | After |
|---|---:|---:|
| `src/engine/DAE/Language.SQL/Emitter.cs` | 395 / 550 (71.8 %) | 546 / 550 (99.3 %) |
| `src/engine/DAE/Language.SQL/Language.cs` | 261 / 461 (56.6 %) | 366 / 461 (79.4 %) |
| `src/engine/DAE/Language.SQL/Keywords.cs` | 0 / 20 (0.0 %) | 20 / 20 (100 %) |
| **area** | **656 / 1,031 (63.6 %)** | **932 / 1,031 (90.4 %)** |

Four lines of `Emitter.cs` are left, in two places, and both are deliberate: the `default:` of `GetTableOperatorKeyword`, whose enum has exactly three values and whose switch has exactly three cases, so nothing short of casting an invalid integer into the enum reaches it; and the three-line explicit `object ICloneable.Clone()`, which forwards to the public `Clone()` - wiring, and the ticket said wiring gets no test. What is left in `Language.cs` is syntax-tree API the emitter never reads: unused constructors and property setters, the typed collection indexers, and the query-shape predicates (`HasJoins`, `IsCompatibleWith`, `FindTableAlias`) that the device calls rather than the emitter.

## What to test, validate and use

**Build, then two filters. Both were run and both are green.**

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ 'SQLTextEmitterTest'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ 'TranslationGoldenTests'"
```

- `SQLTextEmitterTest` - 47 passed, 0 failed, 187 ms.
- `TranslationGoldenTests` (the two device golden fixtures, the existing tests over the same emitter) - 14 passed, 0 failed, 5 s.
- Build: 0 errors, 2 warnings, both pre-existing (`ApplicationTransactionTest`'s two `TestDelegate` obsoletion warnings).

The coverage figures above come from one more run of the same two filters together:

```
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/sqlemitter -- "NUnit.Where=class =~ 'TranslationGoldenTests' || class =~ 'SQLTextEmitterTest'"
```

61 passed, 6 s. That directory was deleted afterwards; nothing was left in the tree.

**What a reviewer should widen to.** The diff touches the engine's SQL emitter (a comment only), one test file, a comment in a second test file and one documentation page. The neighbouring tests a regression would show up in are the two device golden fixtures above, already run. Nothing in the lexer, parser or compiler changed and no build or test infrastructure changed, so the part commands are not called for.

**How the expected values were arrived at, which the file cannot show.** Every expectation was computed by reading the emitter and the base `BasicTextEmitter` before the fixture was first run, not captured from the emitter's output. All 46 cases of the first draft passed on their first run, including the two trailing-space lines and the `1.50` decimal scale. That is the project's rule for this kind of file (plan decision D2: there is no reference runtime, so the text a working system produces is the specification) and it is the one thing a reviewer cannot verify from the file alone.

### What each test verifies

Statements no device builds:

| Test | What it pins |
|---|---|
| `UpdateStatement_SetsItsColumnsAndFilters` | the whole update shape - `set` on its own indented line, the assignment separator, the filter under it; also the only case reaching the bare `null` literal |
| `UpdateStatement_WithNoFilter` | the terminator lands straight after the last assignment when there is no filter |
| `DeleteStatement_Filters` | `delete from` and its indented filter |
| `DeleteStatement_WithNoFilter` | the same with no filter |
| `InsertStatement_FromAQueryExpression` | the query-expression arm of the insert values dispatch |
| `InsertStatement_FromASelectExpression` | the select-expression arm of the same dispatch |
| `Batch_SeparatesItsStatementsWithANewlineAndTerminatesEach` | a batch's separator is a newline and each statement keeps its own terminator |
| `Batch_WithNoStatementTerminator_LeavesOnlyTheNewline` | with the terminator off, only the newline is left - and the one place `UseStatementTerminator` is observable |
| `AStatementClassTheEmitterDoesNotKnow_IsRefused` | error 107202 rather than a statement reduced to its terminator and sent to a server |

Clauses no device builds:

| Test | What it pins |
|---|---|
| `HavingClause_FollowsTheGroupClause` | the `having` clause, whose emit method was wholly unreached |
| `GroupClause_SeparatesItsColumns` | the list separator inside `group by` |
| `OrderClause_SeparatesItsColumns` | the list separator inside `order by`, and that the clause sits at column zero |
| `OrderClause_DescendingAndNullsLast` | the two ternaries line coverage cannot distinguish: `desc`, and `nulls last` |
| `JoinClause_Cross` | the cross-join arm, which emits no `on` |
| `JoinClause_NestedUnderAnotherJoin` | `JoinClause.FromClause.Joins` and the second level of indentation |
| `JoinClause_FullOuter_IsRefused` | error 107178 - the enum has `Full` and the emitter has no text for it |
| `CalculusFromClause_SeparatesItsTableSpecifiers` | two table specifiers in one from clause, the second an aliased sub-query |
| `ATableSpecifierOverNeitherATableNorAQuery_IsRefused` | error 107203 |

Names with a schema - seven `if the schema is not empty` arms, none of them reached before (both shipped devices leave the schema empty and qualify through the connection):

| Test | What it pins |
|---|---|
| `TableExpression_WithASchema` | the arm in `EmitTableExpression` |
| `CreateTableStatement_WithASchema` | the arm in `EmitCreateTableStatement`, and - with two columns - that the list separator is written *before* the newline, so the first column's line ends with a comma and a space |
| `AlterTableStatement_WithASchema` | the arm in `EmitAlterTableStatement` |
| `DropTableStatement_WithASchema` | the arm in `EmitDropTableStatement` |
| `CreateIndexStatement_WithASchemaOnBothTheIndexAndTheTable` | both arms in `EmitCreateIndexStatement` |
| `DropIndexStatement_WithASchema` | the arm in `EmitDropIndexStatement`; `drop index` had no coverage at all |

Data definition the devices leave alone:

| Test | What it pins |
|---|---|
| `AlterTableStatement_AlterColumnArmAlone_InEachShapeOfAlterColumn` | the alter-column arm standing first, in all three shapes an alter column takes |
| `AlterTableStatement_DropColumnArmAlone` | the drop-column arm standing first |
| `AlterTableStatement_AllThreeArmsAtOnce` | the comma placement the three loops' shared `first` flag produces, between arms and within one |
| `CreateIndexStatement_WithADescendingColumn` | `desc` on an index column |

Expressions and literals:

| Test | What it pins |
|---|---|
| `CastExpression_NamesItsDomain` | `cast(x as t)` |
| `ListExpression_AsTheRightSideOfIn` | the spaces inside a list's parentheses: `( 1, 2 )` |
| `DecimalLiteral` (4 arms) | a whole value gains `.0`; a fractional one does not; a negative one keeps its sign; trailing zeros in the scale survive |
| `IsNotNull` | the `is not null` arm, including the two spaces before `is` |
| `TableOperator_Intersect` | `intersect` and the layout of a second select arm |
| `TableOperator_Difference_IsSpelledMinus` | the difference is `minus`, not `except`, although `Keywords` carries both |
| `AggregateCallExpression_DistinctOverTwoArguments` | `distinct` inside an aggregate call, and its argument separator |
| `Concatenation_IsSpelledWithTwoPipes` | the one instruction this emitter spells differently from its base |
| `AnInstructionWithNoKeyword_IsRefused` | error 107204 |
| `UserExpression_ArgumentsAreEmittedWithTheEmittersOwnQuoting` (2 arms) | the clone that emits a user expression's arguments carries `UseQuotedIdentifiers` - the one case here with a real failure mode behind it |
| `CaseExpression_WithASelectorOneWhenAndAnElse` | `case ... when ... then ... else ... end` |
| `Identifiers_AreDelimitedWithDoubleQuotes_AndStarIsNot` | identifiers are double-quoted and `*` is emitted bare even so |
| `Identifiers_AreBare_WhenQuotingIsOff` | with `UseQuotedIdentifiers` off, table and column names are both bare |
| `StringLiteral_DoublesAnApostrophe` | the apostrophe rule, at the layer where it lives |
| `Keywords_AreMatchedExactlyAndInLowerCase` | `Keywords.Contains` - a keyword matches, the same word capitalised does not, a name does not; and with it the 20 lines of `Keywords.cs`, whose backing array is built by reflection and which nothing in the repository calls |

## Where I departed from the ticket, and why

Each of these is a judgement call a reviewer may reverse.

- **The bare `null` literal has no test of its own.** The ticket listed it as a bullet, but the ticket's own worked example for the update statement already contains `"DeptID" = null`, so a standalone test would have duplicated an expectation that was already there. It is a comment at that site instead, naming what it reaches.
- **"Alter table with only an alter-column arm" and "alter column in its three shapes" are one test.** A statement whose only arm is three alter columns shows both the arm standing first and all three shapes, so two tests would have been one behaviour twice.
- **The user-expression cases pin quoting only, not `UseStatementTerminator`.** The ticket asked for both. The terminator is not observable through a clone: a clone only ever emits expressions, and an expression carries no terminator. The terminator setting is pinned directly by the two batch cases instead, and the fixture says so where it would otherwise look like an omission.
- **Two cases the ticket's list did not have.** The coverage re-measure found two lines left after the ticket's corpus: `EmitAlterTableStatement`'s schema arm (the ticket's "five arms" list enumerates six and omits this one, so there are seven) and the add-column loop's separator. The first is `AlterTableStatement_WithASchema`, whose add arm a device golden already covers so that the test contributes the schema and nothing else; the second is a second added column inside the existing all-three-arms test, which is the same shared-flag behaviour that test already exists for. `add a, add b` is not nonsense being pinned - it is PostgreSQL's required spelling, and the dialect emitters override where a dialect wants otherwise.
- **The decimal arms pass their value as text and parse it.** A `[TestCase]` argument reaches a `decimal` parameter through a `double`, which carries no scale, so `1.50` would have arrived as `1.5` and the trailing-zeros arm would have pinned nothing.

## Everything else the ticket asked to be verified by inspection

Each of these was a claim the ticket made and asked a reviewer not to re-litigate; all hold in the file as written.

- The fixture names no device type. Every case instantiates `SQLTextEmitter` itself.
- No case duplicates a device golden except where the handoff says so (`StringLiteral_DoublesAnApostrophe`, one line at the base layer; the add arm of `AlterTableStatement_WithASchema`, present so the schema is the only thing new).
- No case emits an insert with an empty column list, a money, boolean or hexadecimal literal, a null filter clause, or an identifier containing a double quote. The reasons are in the ticket; the first three would pin something that is not valid SQL as the specification, and the last is `bug-a-native-name-containing-a-double-quote-breaks-the-sql` in `tickets/backlog/`, whose reproduction belongs here once somebody works it.
- The two already-pinned oddities are reproduced, not tidied: `select ` with a trailing space, and the two spaces before `is` (here in its `is not null` arm). The fixture's own remarks say which golden file holds each.
- The four refusal tests assert the numeric error code with the `LanguageException.Codes` member named beside it, so renumbering that enum fails here too.

## Tripwires parked, not filed

- **Money, boolean and hexadecimal token types in `SQLTextEmitter.EmitValueExpression`.** These fall through to the base emitter, which writes them in D4 syntax (`$10.5`, `true`, `0x1F`) rather than SQL. Dormant and measured: no SQL device builds a `ValueExpression` with those token types - the D4 compiler and the catalog emitter do, and neither sends its text to a database server. Parked as a `NOTE:` comment at that site, in the form the project's ticket rules give.

## Other changes in the diff

- **`tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs`** carries a comment enumerating the fixtures in this assembly that are `[Parallelizable]`, because a parallel fixture that started an engine or prepared a plan would be affected by that fixture's process-wide switch. Adding a fourth made the count stale, so the comment now says four and names `SQLTextEmitterTest`. The new fixture starts no engine and prepares no plan, so the constraint holds.
- **`docs/coverage-report.md`** gains one paragraph in its hand-written head, after the `debt-realsql-coverage` paragraph: the `0.0 %` row for this slug predates the device golden passes, the targeted re-measure put the area at 63.6 %, this ticket covers the complement, and the same re-measure now puts it at 90.4 %. The generated tables below are untouched - the document's own head says they are regenerated wholesale by `tools/coverage-report/coverage_report.py` - and the `0.0 %` row stays as what the run at the head of the document measured. That file is in no gated set of `tools/docs-size-check`, so no word limit applies.

## Known gaps a reviewer should weigh

- **The dialect emitters are untouched and still have no fixture of their own.** `libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs` and `libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs` override seven and four methods between them; their behaviour is pinned end to end by the two device golden passes and nowhere else. That is the ticket's boundary, not an oversight, but it is the obvious next pass.
- **Coverage says exercised, not verified, except here.** Every case in this fixture asserts the whole emitted string, so for once the two coincide. Worth knowing when reading the 90.4 % beside the rest of the report's numbers, which do not carry that property.
- **No test was added for `Clone()` copying its two settings.** `UseQuotedIdentifiers` is covered through the user-expression cases, which is where it matters; `UseStatementTerminator` is a property copy with no observable effect through a clone, so asserting it would be testing a setter.
- **The fixture is long** - 804 lines for 47 cases, most of it remarks explaining why each case is there rather than in a device golden. That density was deliberate (the ticket asked for the reasoning to travel with the file), but it is the kind of thing a reviewer may want trimmed.

## No pre-existing failures

Nothing failed in any of the runs above, so `tickets/.pre-existing-error.md` was not written.
