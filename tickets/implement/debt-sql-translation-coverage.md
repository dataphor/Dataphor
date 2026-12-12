description: The engine code that writes the SQL text a database server runs is checked today only by driving a whole SQL Server device, so the statements no device happens to build - update, delete, having, batches and a dozen smaller forms - are written by code no test has ever run. Add a fast test that builds those statements directly and pins the text they come out as.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/SQLTextEmitterTest.cs, src/engine/DAE/Language.SQL/Emitter.cs, src/engine/DAE/Language.SQL/Language.cs, src/engine/DAE/Language.SQL/Keywords.cs, src/engine/DAE/Language/Emitter.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, docs/coverage-report.md
difficulty: medium
----
## What this is

`src/engine/DAE/Language.SQL/` holds the last step before a customer's database server: `Language.cs` is a syntax tree for SQL (select, insert, update, delete, the clauses, the expression forms) and `Emitter.cs` (`SQLTextEmitter`) turns a tree into the text that is sent. Every SQL back end goes through it - `libraries/SQLDevice` builds the tree and asks the device's emitter for the text, and the SQL Server and PostgreSQL devices subclass both to add their dialects.

The emitter is a pure function from a tree to a string. It needs no server, no device, no catalog and no connection. This ticket adds one NUnit fixture that builds trees by hand and asserts the text, and nothing else.

## The measurement, corrected

The plan ticket inherited `0.0 % of 1,031 lines` from `docs/coverage-report.md`, measured 2026-11-21 at commit `f6200026`. That is stale: it was taken before `test-device-sql-golden` and `device-pgsql-device-golden` landed, and those passes drive the base emitter through both dialect subclasses.

Re-measured 2026-12-12 at commit `85d8a899`, running only the two device golden fixtures with the coverage collector (`dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/sqlgolden -- "NUnit.Where=class =~ 'TranslationGoldenTests'"`, 14 tests, 5 s):

| File | Lines covered | Coverable |
|---|---:|---:|
| `Emitter.cs` | 395 (71.8 %) | 550 |
| `Language.cs` | 261 (56.6 %) | 461 |
| `Keywords.cs` | 0 (0.0 %) | 20 |
| **area** | **656 (63.6 %)** | **1,031** |

So the hole is no longer the whole area. It is specific, and the list below is that list: the 155 lines of `Emitter.cs` and the 20 of `Keywords.cs` that nothing in the suite has ever run, read off that report. This matters for what to write - a case that re-pins something two device golden files already pin buys nothing, because a change to the base emitter's select, join or create-table text already fails those files.

## Where the tests go, and how they are written

One new file, `tests/DAE.Server.Tests/SQLTextEmitterTest.cs`, class `SQLTextEmitterTest`, `[TestFixture]` and `[Parallelizable]` - nothing it does touches shared state. It is in that project because the project that references the engine assembly is that one, and because `D4EmitterRoundTripTest` (the same kind of test for the D4 emitter) is already there. UTF-8 with no byte-order mark, CRLF, tabs - like `DeviceTranslationGoldenTests.cs` beside it.

**Expected text goes inline, as a list of lines.** Two helpers carry every case:

```csharp
/// <summary>Asserts the text the emitter writes for a statement, one argument per line of it.</summary>
/// <remarks>
/// The lines are joined with a literal carriage return and line feed because that is what TextEmitter.NewLine
/// writes, whatever the platform - so the expectation does not depend on how this source file is stored. One
/// argument per line, rather than one multi-line literal, for a duller reason: several of the emitter's lines end
/// in a space, and inside a one-line literal that space sits in the middle of a source line where no editor and
/// no formatter will quietly eat it.
/// </remarks>
private static void AssertEmits(Statement statement, params string[] expectedLines)

/// <summary>Asserts that the emitter refuses a tree, with the error code the refusal has to carry.</summary>
private static void AssertRefuses(Statement statement, int errorCode)
```

Goldens under `tests/goldens/` were considered and rejected for this pass. They are right for the device passes, where the text comes out of a server-less but otherwise real device and there are 42 files per device; here the input is five lines of tree-building, and putting the tree and its text in one file is the whole readability of the thing. There is also no update switch to regenerate these, which is deliberate: an expected value here is written by reading the emitter, not captured from it.

**The expected text may never be edited to make a later change pass.** There is no reference runtime for this (plan decision D2, and `tickets/rules/10-dataphor.md`): the text a working system produces is the specification. Say that in the fixture's own doc comment, as `DeviceTranslationGoldenTests` does. A difference is either a defect in the change that produced it or a deliberate, reviewed change to what a device sends.

Two oddities in the current output are **already pinned by a device golden file and must not be tidied up here**: `where "Name"  is null` carries two spaces before `is` (`tests/goldens/devices/MSSQL/Query.Restrict.Nil.sql`), and the first line of every select is `select ` with a trailing space (`Query.Table.sql`). Reproduce them; do not fix them, and do not file them.

### Worked examples, measured 2026-12-12

An update statement over `Employee` setting `Name` to `'x'` and `DeptID` to a nil value, where `ID = 7`:

```csharp
AssertEmits
(
	statement,
	"update \"Employee\"",
	"\tset \"Name\" = 'x', \"DeptID\" = null",
	"\twhere (\"ID\" = 7);"
);
```

An `AlterTableStatement` carrying one added column, one altered column and one dropped column at once - all on one line:

```csharp
AssertEmits(statement, "alter table \"Employee\" add \"Extra\" int null, alter column \"Name\" varchar(80) not null, drop column \"Old\";");
```

## The corpus

Each bullet is one `[Test]` (or one test with `[TestCase]` arms where it says so), named for the behaviour rather than the method it reaches. None of these is reached by anything in the suite today.

**Statements no device builds**

- `update`, with two assignments and a where clause; and the same statement with no where clause.
- `delete`, with a where clause; and with none.
- `insert` whose values are a `QueryExpression`, and `insert` whose values are a bare `SelectExpression`. (The `ValuesExpression` form is covered by a device golden; these two arms are not.)
- A `Batch` of two statements: the separator between them is a newline and each keeps its own terminator. Then the same batch with `UseStatementTerminator = false`, where only the newline is left between two statements.
- A statement class the emitter does not know (any `Statement` that is none of its nine, for example a `Block`) is refused with error code **107202** (`LanguageException.Codes.UnknownStatementClass`).

**Clauses no device builds**

- A `having` clause (the whole method is unreached).
- `group by` over more than one column, and `order by` over more than one column - the list separator in each.
- `order by` descending, and with nulls placed last. The ascending/descending choice and the nulls-first/nulls-last choice are each one source line carrying a ternary, so coverage cannot show them; a device golden pins `asc` and `nulls first` only.
- A cross join. A join nested under another join (`JoinClause.FromClause.Joins`, a second level of indentation).
- A `JoinType.Full` join is refused with error code **107178** (`LanguageException.Codes.InvalidJoinType`) - the enum has the value and the emitter has no text for it.
- A calculus from clause with more than one table specifier (`from A, B`), one of them a sub-query with an alias.
- A `TableSpecifier` over an expression that is neither a table nor a query (for example a `ValueExpression`) is refused with error code **107203** (`LanguageException.Codes.UnknownExpressionClass`).

**Names with a schema**

Five separate `if (<name> != String.Empty)` arms are unreached, one each in `EmitTableExpression`, `EmitCreateTableStatement`, `EmitDropTableStatement`, `EmitDropIndexStatement` and two in `EmitCreateIndexStatement` (the index's own schema and the table's). Cover them with statements that set the schema: a select over a schema-qualified table, `create table`, `drop table`, `create index` with both schemas set, and `drop index` with its schema. `drop index` has no coverage at all - the SQL Server device overrides it and the PostgreSQL device issues none.

**Data definition the devices leave alone**

- `alter table` with only an alter-column arm, with only a drop-column arm, and with all three arms at once. The three loops share one `first` flag, so the comma placement when a later arm is the first thing emitted is the behaviour worth having; all three in one statement is the case that shows it.
- `alter column` in its three shapes: no domain name, a domain name with nullability, and a column whose nullability is not being altered at all.
- `create index` with a descending column.

**Expressions and literals**

- A `CastExpression` (`cast(x as varchar(10))`).
- A `ListExpression`, as the right side of an `in` - note the spaces inside its parentheses: `( 1, 2 )`.
- A value expression whose value is null: the `null` keyword. (Devices reach nil through `is null`, never through a bare null literal.)
- A decimal literal, as one test with `[TestCase]` arms: a whole value gains `.0` (`3` emits `3.0`), a fractional one does not (`3.5`, `-2.5`), and trailing zeros in the scale survive (`1.50` emits `1.50`). Measured: .NET's `G` form for `decimal` never goes exponential, so there is no such arm to pin.
- `is not null` (the `is null` arm is covered).
- A `TableOperatorExpression` with `Intersect`, and one with `Difference` - which emits `minus`, not `except`. (`union all` is covered.)
- An aggregate call with `distinct` and with two arguments.
- The `iConcatenation` instruction, which this emitter spells `||` where its base spells something else.
- An instruction with no keyword at all is refused with error code **107204** (`LanguageException.Codes.UnknownInstruction`).
- A `UserExpression` whose arguments are emitted by a clone of the emitter: one case with quoting on and one with it off, so that the clone is shown to carry `UseQuotedIdentifiers` and `UseStatementTerminator` across. This is the only behaviour in the file with a real failure mode behind it - a device definition that turns quoting off would otherwise get quoted identifiers inside every translated operator.
- One `case` expression (with a selector, one `when`, and an `else`). Its text comes from the shared base emitter rather than from this one, so it buys no coverage here; it is in because `case` is one of the forms the work item names and nothing pins it.

**Quoting, stated once at this layer**

- Identifiers are delimited with double quotes, and `*` is emitted bare even so.
- With `UseQuotedIdentifiers = false` every name is emitted bare. Both of these are device settings a definition written for an earlier release carries, which is why they are pinned here rather than left to the dialects.
- A string literal containing an apostrophe doubles it (`'O''Brien'`). A device golden pins this too, through the SQL Server dialect; it is worth one line at the base layer because that is where the rule lives.

**`Keywords`**

- `Keywords.Contains` with a keyword (`"select"` - true), with the same word capitalised (`"Select"` - false, the list is lower case and the comparison is not folded) and with a name that is not a keyword (false). Nothing in the repository calls this method; it is public on a type a custom device extension can reach, and its backing array is built by reflection in a static initializer, so this is the only thing that would notice if it broke. Three asserts, one test, and the 20 coverable lines of `Keywords.cs` with it.

## Edge cases & interactions

- **Do not touch the dialect emitters.** `libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs` and `libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs` override seven and four methods between them. Every case here instantiates `SQLTextEmitter` itself. A dialect's own overrides belong with whatever ticket makes those devices testable; the subclass behaviour is already pinned end to end by the two golden passes. *Verified by inspection of the new file: it names no device type.*
- **Do not duplicate the device goldens.** Before writing a case, check it against the covered/uncovered split above and against `tests/goldens/devices/MSSQL/`; the corpus above is already the complement. If a case you want is not in the list, say in the handoff why you added it. *Verified by inspection.*
- **An insert with no columns named** emits `insert into "Employee"()`, which is not valid SQL anywhere. No device builds that shape. It is deliberately **not** in the corpus: pinning it would record nonsense as the specification. *Verified by inspection; recorded here so a reviewer does not ask for it.*
- **Money, boolean and hexadecimal literals** come out of the shared base emitter as D4 syntax (`$10.5`, `true`, `0x1F`), which is not SQL. Measured, and dormant: no SQL device builds a `ValueExpression` with those token types - they are built only by the D4 compiler and the catalog emitter. Leave them out of the corpus for the same reason as the empty column list, and add one `NOTE:` tripwire at `SQLTextEmitter.EmitValueExpression` saying so, in the form the project's ticket rules give: fine now; if a device ever pushes one of those token types down, this override has to handle it. *Verified by the comment existing at that site.*
- **A filter clause whose expression is null** (`new WhereClause(null)`) is refused by the base emitter with `UnknownExpressionClass` and the text `"null"` in the message. Not in the corpus - no device builds an empty filter and the arm belongs to the base emitter's dispatch, not to this one. *Verified by inspection.*
- **An identifier that already contains a double quote** is emitted unescaped, which breaks the statement. That is a defect, not a characterization case: it is `bug-a-native-name-containing-a-double-quote-breaks-the-sql` in `tickets/backlog/`, whose reproduction belongs in this fixture once someone works it. **Do not add a case that pins the broken text** - an expected value that is known to be wrong is the one thing these files may not hold. *Verified by inspection: no case in the new file emits an identifier containing a quote.*
- **The emitter's whitespace is what reaches the server.** Both shipped devices set `ShouldNormalizeWhitespace = false`, so the tabs and newlines pinned here are not collapsed on the way out. Worth knowing before deciding any of this is cosmetic. No test of its own - it is a device setting, and `SQLDevice` owns it.
- **Error codes are a compatibility surface.** Assert the numeric code with the enum member named in a comment beside it, as `DeviceTranslationGoldenTests.UnsupportedCase` does, so that a renumbering of `LanguageException.Codes` fails here too. *Verified by the four refusal tests.*
- **`((ICloneable)emitter).Clone()`** is a three-line forward to `Clone()` and stays uncovered. Clone's actual behaviour - copying the two settings - is covered by the `UserExpression` cases. Wiring gets no test.

## TODO

**Write the fixture**

- Add `tests/DAE.Server.Tests/SQLTextEmitterTest.cs` with the two helpers and the fixture doc comment (what this layer is, that it needs no server, that an expected value may not be edited to make a change pass, and the two already-pinned oddities not to tidy).
- Write the corpus above, grouped in the order it is listed, one test per behaviour.
- Add the `NOTE:` tripwire at `SQLTextEmitter.EmitValueExpression` about the money, boolean and hexadecimal token types. Preserve that file's tabs, CRLF and byte-order-mark state.

**Check it**

- `dotnet build Dataphor.slnx` - a build error is never left for CI.
- `dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ 'SQLTextEmitterTest'"` - the new fixture.
- `dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ 'TranslationGoldenTests'"` - the two device golden fixtures, the existing tests that cover the same emitter. 14 tests, about 5 s. Nothing else: this ticket adds a test file and one comment, and the wider run is review's.
- Name both filters in the handoff.

**Record it**

- Add one short paragraph to `docs/coverage-report.md`, after the *Tickets this pass filed* table and in the shape of the paragraph already there about `debt-realsql-coverage`: the `0.0 %` row for `debt-sql-translation-coverage` was measured before the device golden passes landed, a targeted re-measure on 2026-12-12 put the area at 63.6 % of 1,031 lines, and this ticket covers the complement. Do not regenerate the tables; the head of that document is hand-written and says so.
- No migration note and no architecture page: nothing an application, a deployment script or a custom extension could notice changes. Say so in the handoff so review does not ask.
