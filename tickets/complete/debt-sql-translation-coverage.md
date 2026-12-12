description: The code that writes the SQL text a customer's database server runs was only ever checked by driving a whole SQL Server device, so the statements no device happens to build - update, delete, having, batches and a dozen smaller forms - had never been run by a test. A new fast test builds those statements directly and pins the exact text they come out as.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/SQLTextEmitterTest.cs, src/engine/DAE/Language.SQL/Emitter.cs, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs, docs/coverage-report.md
----
## What landed

One new NUnit fixture, `tests/DAE.Server.Tests/SQLTextEmitterTest.cs` (804 lines, 47 cases: 41 `[Test]` and 6 `[TestCase]` arms), which builds SQL syntax trees by hand and asserts the text `SQLTextEmitter` writes for them. No server, no device, no catalog, no connection. Plus two `NOTE:` tripwires in the emitter, one stale comment corrected, and one paragraph in the coverage report.

Nothing an application, a deployment script or a custom C# extension could notice changed, so there is no migration note and no architecture page. The only change to shipped code is two comments.

## The measurement

Measured with the coverage collector over the new fixture and the two device golden fixtures together, before and after. Re-measured in review from the same command and matching to the line:

| File | Before | After |
|---|---:|---:|
| `src/engine/DAE/Language.SQL/Emitter.cs` | 395 / 550 (71.8 %) | 546 / 550 (99.3 %) |
| `src/engine/DAE/Language.SQL/Language.cs` | 261 / 461 (56.6 %) | 366 / 461 (79.4 %) |
| `src/engine/DAE/Language.SQL/Keywords.cs` | 0 / 20 (0.0 %) | 20 / 20 (100 %) |
| **area** | **656 / 1,031 (63.6 %)** | **932 / 1,031 (90.4 %)** |

Four lines of `Emitter.cs` are left, in two places, and both are deliberate: the `default:` of `GetTableOperatorKeyword`, whose enum has exactly three values and whose switch has exactly three cases, so nothing short of casting an invalid integer into the enum reaches it; and the three-line explicit `object ICloneable.Clone()`, which forwards to the public `Clone()` - wiring, and the ticket said wiring gets no test. What is left in `Language.cs` is syntax-tree API the emitter never reads: unused constructors and property setters, the typed collection indexers, and the query-shape predicates (`HasJoins`, `IsCompatibleWith`, `FindTableAlias`) that the device calls rather than the emitter.

## What each test verifies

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

## Where the implementation departed from the ticket

Each was a judgement call; review weighed all five and reversed none.

- **The bare `null` literal has no test of its own.** The ticket listed it as a bullet, but the ticket's own worked example for the update statement already contains `"DeptID" = null`, so a standalone test would have duplicated an expectation that was already there. It is a comment at that site instead, naming what it reaches.
- **"Alter table with only an alter-column arm" and "alter column in its three shapes" are one test.** A statement whose only arm is three alter columns shows both the arm standing first and all three shapes, so two tests would have been one behaviour twice.
- **The user-expression cases pin quoting only, not `UseStatementTerminator`.** The ticket asked for both. The terminator is not observable through a clone: a clone only ever emits expressions, and an expression carries no terminator. The terminator setting is pinned directly by the two batch cases instead, and the fixture says so where it would otherwise look like an omission.
- **Two cases the ticket's list did not have.** The coverage re-measure found two lines left after the ticket's corpus: `EmitAlterTableStatement`'s schema arm (the ticket says "five arms" and then enumerates six, omitting this one, so there are seven) and the add-column loop's separator. The first is `AlterTableStatement_WithASchema`, whose add arm a device golden already covers so that the test contributes the schema and nothing else; the second is a second added column inside the existing all-three-arms test, which is the same shared-flag behaviour that test already exists for.
- **The decimal arms pass their value as text and parse it.** A `[TestCase]` argument reaches a `decimal` parameter through a `double`, which carries no scale, so `1.50` would have arrived as `1.5` and the trailing-zeros arm would have pinned nothing.

## Other changes in the diff

- **`src/engine/DAE/Language.SQL/Emitter.cs`** carries the `NOTE:` at `EmitValueExpression` about the money, boolean and hexadecimal token types (below), and the `NOTE:` at `EmitAlterTableStatement` review added (below).
- **`tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs`** carries a comment enumerating the fixtures in this assembly that are `[Parallelizable]`, because a parallel fixture that started an engine or prepared a plan would be affected by that fixture's process-wide switch. Adding a fourth made the count stale, so the comment now says four and names `SQLTextEmitterTest`. The new fixture starts no engine and prepares no plan, so the constraint holds.
- **`docs/coverage-report.md`** gains one paragraph in its hand-written head, after the `debt-realsql-coverage` paragraph: the `0.0 %` row for this slug predates the device golden passes, the targeted re-measure put the area at 63.6 %, this ticket covers the complement, and the same re-measure now puts it at 90.4 %. The generated tables below are untouched - the document's own head says they are regenerated wholesale by `tools/coverage-report/coverage_report.py` - and the `0.0 %` row stays as what the run at the head of the document measured. That file is in no gated set of `tools/docs-size-check`, confirmed by running it.

## How to test and validate

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ 'SQLTextEmitterTest'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ 'TranslationGoldenTests'"
```

The coverage figures above come from one run of the two filters together:

```
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/sqlemitter -- "NUnit.Where=class =~ 'TranslationGoldenTests' || class =~ 'SQLTextEmitterTest'"
```

`artifacts/` is git-ignored; the results directory was deleted after each measurement and nothing was left in the tree.

## Review findings

Read the implement diff (`ticket(implement): debt-sql-translation-coverage`) before the handoff, then the emitter, its base, and the syntax-tree constructors the fixture uses.

**Checked by reading.** Every one of the 47 expectations was re-derived by tracing `SQLTextEmitter` and `BasicTextEmitter` - indentation level by indentation level, including the trailing space after `select `, the comma-before-newline in `create table`, the two spaces in `is not null`, and the `first`-flag comma placement across the three alter-table loops - rather than taken from the green run. All 47 are what the emitter writes. The claims the fixture's own comments make were checked against their sources: `tests/goldens/devices/MSSQL/Query.Table.sql` does carry `select ` with a trailing space and `Query.Restrict.Nil.sql` does carry two spaces before `is null`; `TSQLTextEmitter` does override `EmitDropIndexStatement`; `TableOperator` has three values against three switch cases; `Keywords.Contains` has no caller anywhere in the repository (the one grep hit is the unrelated `Language.D4.Keywords`); and the base emitter does write money, boolean and hexadecimal values in D4 spelling, as the new `NOTE:` says. Source hygiene: no byte-order mark, CRLF throughout, tabs only, no trailing whitespace, and no file in the diff reformatted. `docs-size-check`, `docs-link-check`, `docs-migration-notes` and `path-hygiene-check` all pass.

**Checked by measuring.** The published coverage figures were re-measured from the handoff's own command and match to the line: `Emitter.cs` 546/550, `Language.cs` 366/461, `Keywords.cs` 20/20, area 932/1,031 (90.4 %). The four uncovered `Emitter.cs` lines are 226 and 704-706 - exactly the `GetTableOperatorKeyword` default and the explicit `ICloneable.Clone` the handoff names, and no third place. All 95 uncovered `Language.cs` lines were attributed to their members: unused constructors and setters, the typed collection indexers, and `HasJoins`, `FindTableAlias` and `IsCompatibleWith` - so the characterization in `docs/coverage-report.md` is accurate as written.

**Checked against the ticket.** Every bullet of the implement ticket's corpus was matched to a case in the file. Nothing was dropped; the five departures above are each sound; and the implementer's correction of the ticket's schema-arm count is right.

**Tests run - one set, once.** `dotnet build Dataphor.slnx` (0 errors; 203 warnings on the full build, none new - the test project's only two are `ApplicationTransactionTest`'s `TestDelegate` obsoletions), then one filter covering `SQLTextEmitterTest`, both `TranslationGoldenTests` fixtures, `CompiledScalarExpressionTest`, `CliOutputEncodingTest`, `MSSQLStoreConnectionStringTest` and `TerminalServiceUtilityTest`: **81 passed, 1 skipped, 50 s**. The skip is the `Exceptions` coverage script, a `known-failure` entry in `tests/DAE.Server.Tests/coverage-manifest.json` owned by `test-pre-3-1-scripts-policy`; it is unrelated to this diff and `tickets/.pre-existing-error.md` was not written. That ring rather than a wider one because the diff's only shipped-code change is a comment: the regression surface is the new fixture, the existing tests over the same emitter, and the one claim the diff actually makes about behaviour - that a fourth `[Parallelizable]` fixture is safe beside `CompiledScalarExpressionTest`'s process-wide switch. Nothing in the assembly overrides NUnit's level of parallelism, so that concurrency is real and was worth running rather than reading. No part command: nothing in the build or test infrastructure, the lexer, the parser or the compiler changed.

**Fixed in this pass: nothing.** Not for lack of looking - there was no defect in the diff to fix. The one inaccuracy found is in the handoff's prose rather than in the code, and is corrected below.

**Tests cut: none, and tests added: none.** Four cases were weighed against the bar and all four kept. The two insert arms emit identical text, which looks like one behaviour twice; they are not - they pin that each arm of the values dispatch produces a statement rather than nothing, and they are what made the missing third arm visible (below). `Keywords_AreMatchedExactlyAndInLowerCase` covers a method with no caller in this repository, which is close to testing dead code; it stays because the backing array is built by reflection over the class's own literals, it is public on a type a custom device extension reaches, and nothing else in the tree would notice if that initializer broke. `CaseExpression_WithASelectorOneWhenAndAnElse` and `StringLiteral_DoublesAnApostrophe` both restate base-emitter behaviour a device golden already covers end to end, and both are one line at the layer where a device actually asks for the text; the fixture says so in each case rather than implying more. Nothing was added: the only new case this review would want is the reproduction of the defect found, and that belongs with its fix - a case pinning the broken text now would record it as the specification, which this fixture may not do.

**Ticket filed: one.** `tickets/backlog/debt-sql-emitter-silently-drops-what-it-cannot-write.md`. Two of `SQLTextEmitter`'s dispatch points write nothing for input they do not recognise where the other nine refuse: `EmitInsertStatement`'s dispatch on `Values` and `EmitFromClause`'s on the clause class. Verified against the built engine assembly, not inferred: an insert into `Employee(ID, Name)` whose values are a field reference, a user expression or `null` emits `insert into "Employee"("ID", "Name")` followed by a tab and the terminator in all three cases, and a select over a third `FromClause` subclass emits `select` and the projection with the from clause simply gone. Filed rather than fixed in this pass because turning a silent miss into an exception is a behaviour a custom C# extension could notice and so needs a migration-notes entry in the same commit. It reaches the filing bar as a boundary invariant rather than two instances: the rule is that this emitter never hands a server a statement with a piece missing, which the fixture spends four cases asserting and which `SQLDevice.FindSelectExpression` already enforces at its own seam. Both holes are dormant today - the device keeps the same invariant where it builds these trees - so the ticket is `debt-`, with `severity: wrong-result` and `likelihood: contrived`. Site-claim grep run first: the only other open ticket on this file is `bug-a-native-name-containing-a-double-quote-breaks-the-sql`, a different site and a different cause.

**Tripwire parked: one.** `EmitAlterTableStatement` writes one action keyword per item (`add a, add b`) and will mix all three arms in one statement, which is PostgreSQL's spelling and which SQL Server refuses - measured against SQL Server LocalDB on 2026-12-12, both the repeated-`add` body and the mixed-arm body fail with Msg 156, where SQL Server's own list form (`add a int null, b int null`) is accepted. It is latent, and not for the reason the handoff gave: **neither dialect emitter overrides `EmitAlterTableStatement`**, so nothing fixes the spelling up for SQL Server. What keeps it harmless is `SQLDevice.TranslateAlterTableNode`, which builds one `AlterTableStatement` per column change and batches them, so no multi-item statement ever reaches a server. Parked as a `NOTE:` at that method with the measurement and the condition. `AlterTableStatement_AllThreeArmsAtOnce` is still right to exist - the shared `first` flag is real branching - and the fixture's own remark about it is accurate; only the handoff's justification for it was wrong.

The handoff's other tripwire, the `NOTE:` about money, boolean and hexadecimal token types falling through to the base emitter, was re-read against `BasicTextEmitter.EmitValueExpression` as `bug-d4-emitter-malformed-output` left it and is accurate.

**Accepted tradeoffs met: none.** No `NOTE:` at any site in the diff recorded a previously declined finding.

**Known gaps, carried forward rather than filed.**

- **The dialect emitters still have no fixture of their own.** `libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs` and `libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs` override six and four methods between them; their behaviour is pinned end to end by the two device golden passes and nowhere else. That is the ticket's boundary, not an oversight, and it is the obvious next pass. (The handoff said seven and four; `grep -c "protected override"` over the two files gives six and four, and the PostgreSQL emitter adds two new `protected virtual` methods of its own on top of its four overrides.)
- **Coverage says exercised, not verified, except here.** Every case in this fixture asserts the whole emitted string, so for once the two coincide. Worth knowing when reading the 90.4 % beside the rest of the report's numbers, which do not carry that property.
- **No test for `Clone()` copying its two settings.** `UseQuotedIdentifiers` is covered through the user-expression cases, which is where it matters; `UseStatementTerminator` is a property copy with no observable effect through a clone, so asserting it would be testing a setter.
- **The fixture is long** - 804 lines for 47 cases, most of it remarks explaining why each case is here rather than in a device golden. It was left at that length: the density was asked for by the ticket, and at 804 lines it is the ninth-largest file in a test project whose largest is 2,149, so it is not out of line with its neighbours.

## No pre-existing failures

Nothing failed in any run above, so `tickets/.pre-existing-error.md` was not written. The one skip - the `Exceptions` coverage script - is a `known-failure` manifest entry already owned by `test-pre-3-1-scripts-policy`, not a failure and not this diff's.
