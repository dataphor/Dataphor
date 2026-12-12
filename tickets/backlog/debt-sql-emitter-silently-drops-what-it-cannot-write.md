description: Two places in the code that writes the SQL text a database server runs quietly skip anything they do not recognise instead of refusing it, so a statement can be sent with a piece missing. Every other place in the same file refuses, and so does the layer above it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Language.SQL/Emitter.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/SQLTextEmitterTest.cs, docs/migration-notes/
repro: verified
severity: wrong-result
likelihood: contrived
tradeoffs: Nothing in the repository can reach either hole today - the device that builds these trees keeps the same rule at its own seam - so the whole ticket is insurance against a shape no shipped code builds, and it turns a silent miss into an exception, which is a behaviour a custom extension could notice.
----
## The invariant this is about

`SQLTextEmitter` (`src/engine/DAE/Language.SQL/Emitter.cs`) turns a SQL syntax tree into the text sent to a customer's database server. It is the last step before the wire, so a piece of a tree it cannot write must stop the statement rather than leave a gap in it. Nine of its dispatch points hold that rule: an unknown statement class, an unknown expression class, a table specifier over neither a table nor a query, a join type with no text, an instruction with no keyword - each raises a `LanguageException` with its own code, and `tests/DAE.Server.Tests/SQLTextEmitterTest.cs` has a case for four of them. The layer above keeps the same rule: `SQLDevice.FindSelectExpression` raises `SQLException.Codes.InvalidStatementClass` when a translated table expression is neither a query nor a select.

Two dispatch points do not. They fall off the end of their `if` chain and write nothing.

## The two sites

**The insert statement's values.** `EmitInsertStatement` writes the table and the column list, then dispatches on `insertStatement.Values` across `ValuesExpression`, `QueryExpression` and `SelectExpression` with no final arm. Anything else - and `null` - leaves the statement with no values at all. Measured 2026-12-12 against the built engine assembly, for an insert into `Employee(ID, Name)` whose values expression is a plain field reference, a user expression, or null, the emitter returns, identically in all three cases:

```
insert into "Employee"("ID", "Name")
	;
```

That is the exact failure the fixture's `AStatementClassTheEmitterDoesNotKnow_IsRefused` exists to prevent one level up: a statement reduced to its terminator and handed to a server.

**The from clause.** `EmitFromClause` dispatches on `AlgebraicFromClause` and `CalculusFromClause` with no final arm. `FromClause` is public and abstract, so a custom device extension can add a third subclass; one reaches the emitter and the whole clause vanishes. Measured the same way, a select projecting `ID` over a third `FromClause` subclass returns:

```
select 
	"ID";
```

which is worse than a visible break: it is a statement a server may well accept and answer wrongly.

**A null from clause is not part of this.** `EmitSelectExpression` always calls `EmitFromClause`, and a select with no from clause is legitimate - the same probe returns `select \r\n\t1;` for one, which is valid SQL. So the from-clause arm has to refuse a non-null clause it does not recognise and stay silent for `null`.

## Why it is filed rather than fixed where it was found

The change is small - two refusal arms - but it converts a silent miss into a thrown exception, which the project's compatibility rules treat as something a custom C# extension could notice, so it needs a migration-notes entry in the same commit and is not a review-pass fix. It was found by the review of `debt-sql-translation-coverage`, whose two insert-arm tests are what made the missing third arm visible; that ticket deliberately added no case for either hole, because a test pinning the truncated text would record broken output as the specification.

## What a fix has to settle

- **Which error code.** `LanguageException.Codes.UnknownExpressionClass` (107203) is what the two neighbouring expression dispatches already raise, and reusing it adds no code to the compatibility surface. Worth a moment's thought anyway: the message carries only a type name, and a reader seeing it would not know whether an insert's values or a from clause was at fault.
- **Whether the insert arm should also refuse `null`.** It should, on the same argument, but `null` is the one case where a caller might have meant "no values" rather than "values I could not translate".
- **The reproduction.** Both arms belong in `tests/DAE.Server.Tests/SQLTextEmitterTest.cs` beside the four refusal cases already there, asserting the numeric code with the `LanguageException.Codes` member named next to it, as that fixture does. The legitimate null-from-clause case belongs with them, so that the arm is pinned as narrow rather than as a blanket refusal.
- **Nothing in the dialect emitters.** Neither `TSQLTextEmitter` nor the PostgreSQL emitter overrides either method, so one site each is the whole fix.
