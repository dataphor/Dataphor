description: Opening a list over a view or a selection of columns read the whole underlying table when Dataphor had to work out part of the query itself, so a large list took seconds to open. It now opens at once.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, tests/DAE.Server.Tests/TestEnvironment.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
repro: verified
----
# A list over a view or a projection no longer reads its whole source when it opens

## Background

A *browse* (`BrowseNode`) serves a cursor that moves both ways and searches, which is what every list in a form uses. It is a set of statements, called variants. Where a SQL device sorted the rows by its own rules and the engine evaluates part of the source, `BrowseNode.InsertBeneathEngine` puts each variant's filter and sort beneath the engine's operators, so that the device does both. Anything it cannot pass is read whole into a copy the engine sorts (`BrowseCopyTable`). A view and a projection used to take the copy.

## What was built

- `InsertBeneathEngine` passes three more operators: `over` and `remove` where no duplicates have to be removed (`!DistinctRequired`), and a view.
- For a view, the variant still names the view, and carries the expression to compile in place of the view's own. `ViewIdentifierExpression`, internal and beside `DerivedTableVarNode` in `TableNodes.cs`, holds the two. `Compiler.CompileExpression` has a `case` for it, and `EmitDerivedTableVarNode` hands the expression to the node.
- `DerivedTableVarNode.DetermineDataType` still has one compile call, which takes the substitute or the view's own expression, so `bug-a-view-reads-the-callers-session-table` (backlog) can wrap both at once.
- `DerivedTableVarNode.EmitStatement` returns the same kind of expression when the node holds a substitute, except for `ForRemote`. `InternalClone` copies the substitute, which the ticket had not asked for: a copy without it would emit the plain view.

## Measured

SQL Server 2016 LocalDB, Debug, 200,000 rows, one run each, milliseconds to open the list and read a row. The list asked for an updateable cursor.

| List | Before | After |
|---|---|---|
| a view ending in a restriction | 7,215 | 10 |
| a view ending in `add` | 9,324 | 8 |
| a view under a `rename` | 7,780 | 6 |
| `over { K }` | 7,284 | 6 |
| `remove { V }` | 7,490 | 7 |

Afterwards, moving to the last row took 4 ms or less in each case, and so did going back 20 rows and searching.

## Tests

No case was added or removed, so the counts in `AGENTS.md` stand. All of this is in `DeviceBrowseProbe`, which `ABrowseOverADeviceSequenceKeepsOneSequence` runs on both live devices:

- **Two more questions**, `remove` and a view of a view, walked both ways and from every row like the others.
- **`CompareSequences`**: a list over the view, the view of a view, `over` and `remove` shows the sequence of the same rows written in place. This is the reproduction. With the engine at HEAD all four fail on SQL Server and on PostgreSQL 16, showing D4's order.
- **`CheckRights`**: a user who may read the view and not the table opens the list, twice, after another user has compiled the same text; a user who may not read the view is refused. It passes with the old engine too, because it guards the design rather than reproducing the defect. With the rejected design switched on (the view's expression written in place of its name) it fails for both users.

`TestEnvironment.MSSQLDeviceUser` and `PGSQLDeviceUser` now take the user's ID, because the PostgreSQL device needs a login for each of the two new users.

Filters run, all passing, with both `DATAPHOR_TEST_MSSQL` and `DATAPHOR_TEST_PGSQL` set where they apply:

- `Name=ABrowseOverADeviceSequenceKeepsOneSequence` and `Name=AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers`, in `LiveDeviceTest` and `LivePGSQLDeviceTest`
- `CursorTest`, `OperatorOwnerLosesRightTest`, `ApplicationTransactionTest`, `ViewTagPrecedenceTest`, `HeldPlanStalenessTest`, `StatementChangeCheckTest`
- the coverage scripts `Views`, `ViewUpdatability`, `ApplicationTransactions` and `Security`; `ViewDependencies` failed in the way its manifest entry records

## Not tested

- **SQL Server 2022**, the supported minimum. Only 2016 LocalDB was available.
- **View modifiers** (`V with { ... }`) and **`ForRemote` emission** have no test. Both were read again in review, and a view defined with a modifier was walked by hand.

## Found on the way

The view of a view was first written as `where V > 0` and still took D4's order. That is not the view: the same condition with no view does the same at HEAD, and makes the list read and sort its whole source on every reposition. Filed as `bug-a-range-on-another-column-sorts-the-whole-list` (backlog), with the cause.

## Documentation

- The last bullet of `whose-answer-a-device-gives.md` names the new operators and what is still copied.
- The migration note on lists that keep one order is amended in place, and its key in `pages.tsv` recomputed. Its timing was measured on a list over a view, which is no longer slow, so it now quotes a range: 50,000 rows in 3 s. The page has to stay within 4,000 words and `check_size.py` passes.
- K72 in `known-defects.md` was read and is still right.

## Review findings

**No defect was found in the change, and review changed no source, test or document.** It read the implement diff (`ticket(implement): a-list-over-a-view-reads-its-whole-source-on-opening`) before the handoff.

### Checked by reading

- **The text put in place of the view is the view's own.** `create view` stores what the compiled plan emits (`Compiler.cs`, `node.View.InvocationExpression = planNode.EmitStatement(EmitMode.ForCopy)`), so emitting the view's source node again relies on nothing new.
- **Rights.** The view's node stays in every statement, checks the user's right to the view, and compiles and binds what is beneath it as the view's owner.
- **Application transactions.** The statements compile where names do not map to the transaction's copies. The tables in the text are already bound to them (`ApplicationTransactionUtility.SetExplicitBind`, which goes down through a view).
- **What still takes the copy.** Every compiled statement still goes through `KeepsDeviceSequence`. An operator the insertion cannot pass ends in the copy, not in a wrong order.
- **Other uses of the expression class.** Only `Compiler.CompileExpression` switches on the class name.
- **Documentation.** The architecture page, the migration note, K72 and the backlog ticket match the code. `check_size.py`, `check_notes.py`, `check_links.py` and `check_paths.py` pass.

### Checked by running, on SQL Server 2016 LocalDB and PostgreSQL 16

The handoff listed changes through such a list, and application transactions, as not repeated on the final code. Both were run by hand with the `dataphor` tool, and the two servers gave identical output.

- **Update, delete and insert** through a list over four views (a restriction, a rename, an `adorn`, and a view of a view with a left join) and over the restriction written in place, each outside and inside an application transaction. All ten left the same rows in the table, and the cursor was on the right row after each change.
- **A view that left joins a device's table the transaction does not copy to a table it does**, directly, through a second view, and under an `over`. Each list showed the transaction's uncommitted changes in both directions, as the expression written in place did.
- **Eighteen shapes of view** walked forward, backward and from a searched row, among them `having`, `without`, `union`, a quota, a row lookup, `redefine`, an inner join and a view with a modifier. Each kept one sequence.

`having` and `without` show D4's order. That is not from this work: they give it in a forward-only `order by` too.

### A test tried and not kept

A check of the application transaction case was written into `DeviceBrowseProbe` and passed. To see whether it could fail, the engine was made to use the view's stored expression in place of the node's text. The check still passed, because a view's copy inside a transaction stores the names of the transaction's tables. `CompareSequences` did fail, on the view of a view, on both servers. So the new check guarded nothing this change could break, and it was removed. The engine source was restored and rebuilt before the runs below.

### Tests

The live fixtures and the neighbouring cursor, view, rights and derivation tests, once each, after the last build. All passed.

- `LiveDeviceTest`: 29 passed. `LivePGSQLDeviceTest`: 38 passed. The corpus case of each is reported as Skipped, which is how it gives its roll-up when the failures are the recorded ones.
- 110 cases of `CursorTest`, `OperatorOwnerLosesRightTest`, `ApplicationTransactionTest`, `ViewTagPrecedenceTest`, `HeldPlanStalenessTest`, `StatementChangeCheckTest`, `AlteredKeyEnforcementTest`, `CreateStatementTagRerunTest`, `ConnectionTransactionLevelTest`, `TypeChangeSummaryTest`, `FrontendDerivationGoldenTest`, `FormCustomizationTest` and the device translation goldens.
- The coverage scripts `ApplicationTransactions`, `Browse`, `CursorLibrary`, `CursorOpenFailure`, `Cursors`, `Orders`, `Security`, `SecurityLibrary`, `SerializationViews`, `SessionAndProcessScopedTables`, `SessionTables`, `TestProject`, `ViewUpdatability` and `Views`, and one other case named `Security`: 15 passed. `ViewDependencies` failed in the way its manifest entry records.

The timings in *Measured* are the implement stage's and were not repeated.

### Disposition

- **Minor, fixed here:** none; nothing found needed a change.
- **Major, filed:** none. `bug-a-range-on-another-column-sorts-the-whole-list`, filed by the implement stage, covers the one related slowness that remains.
- **Tripwires:** none added. The limit worth knowing, that a plan turned into text loses the substitute, is already in the remarks of `ViewIdentifierExpression`.
