description: Opening a list over a view or a selection of columns read the whole underlying table when Dataphor had to work out part of the query itself, so a large list took seconds to open. It now opens at once; review the change.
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

- **Changing rows through such a list, and an application transaction over a view that is not translated.** The plan stage measured both on a prototype of this design. They were not repeated on the final code and no test covers them over a device.
- **View modifiers** (`V with { ... }`) and **`ForRemote` emission** were checked by reading: the constructor of `ViewIdentifierExpression` copies the modifiers, and `EmitStatement` returns the plain name for `ForRemote`.
- **SQL Server 2022**, the supported minimum. Only 2016 LocalDB was available.

## Found on the way

The view of a view was first written as `where V > 0` and still took D4's order. That is not the view: the same condition with no view does the same at HEAD, and makes the list read and sort its whole source on every reposition. Filed as `bug-a-range-on-another-column-sorts-the-whole-list` (backlog), with the cause.

## Documentation

- The last bullet of `whose-answer-a-device-gives.md` names the new operators and what is still copied.
- The migration note on lists that keep one order is amended in place, and its key in `pages.tsv` recomputed. Its timing was measured on a list over a view, which is no longer slow, so it now quotes a range: 50,000 rows in 3 s. The page has to stay within 4,000 words and `check_size.py` passes.
- K72 in `known-defects.md` was read and is still right.
