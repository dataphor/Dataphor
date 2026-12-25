description: Opening a list over a view or a selection of columns reads the whole underlying table when Dataphor has to work out part of the query itself, so a large list takes seconds to open; make it open at once again.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/ProjectNode.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
----
# A list over a view or a projection reads its whole source when it opens

## Background

A *browse* (`BrowseNode`) serves a cursor that moves both ways and searches, which is what every list in a form uses. It is a set of statements, called variants, each reading forward or backward from some row. Where a SQL device sorted the rows by its own rules (text, or a `Guid` on SQL Server) and the engine evaluates part of the source, all of the variants have to use one comparison:

- `BrowseNode.InsertBeneathEngine` puts each variant's filter and sort beneath the engine's `where`, `add`, `adorn`, `rename` or left join, so the device does both. Fast, in the database's order.
- Anything else is read whole into a copy the engine sorts (`BrowseCopyTable`), in D4's order. `BrowseNode.IsCopied` decides, by compiling one variant of each kind and looking at the result (`KeepsDeviceSequence`).

A view (`DerivedTableVarNode`) and a projection (`over`, `remove`) take the copy today. This ticket makes the insertion pass both.

## Design

**A projection that keeps a key.** Two more cases in `InsertBeneathEngine`: `ProjectExpression` with `ProjectNode`, and `RemoveExpression` with `RemoveNode`, each only when `!DistinctRequired`. The names pass unchanged, and a projection's columns are always among its source's. A projection that does remove duplicates goes on taking the copy: `ProjectTable` compares neighbouring rows, and `EnsureEngineSequenceNode` sorts beneath it.

**A view.** The view's node has to stay in the variant, because it is what checks the user's right to the view and switches to the owner's rights beneath it. So the variant names the view as before and carries, beside the name, the expression to compile in place of the view's own:

- An expression class deriving from `TableIdentifierExpression`, holding the name and an `InvocationExpression`. The prototype called it `ViewIdentifierExpression`. Make it `internal` and put it beside `DerivedTableVarNode`, not in `Language.cs`: it is not D4, the parser never produces it, and `D4TextEmitter` writes only the name. Say that last point in its comment.
- `Compiler.CompileExpression` switches on the class's name, so it needs a `case` beside `"TableIdentifierExpression"`. From there the name resolves exactly as it does today, application-transaction mapping and modifiers included, because `CompileIdentifierExpression` hands the expression on as the `statement` argument.
- `Compiler.EmitDerivedTableVarNode(Plan, Statement, DerivedTableVar)` takes the substitute off that `statement` and gives it to the node before `DetermineDataType`.
- `DerivedTableVarNode.DetermineDataType` compiles the substitute where there is one and the view's `InvocationExpression` otherwise, inside the security context and the application-transaction creation context it already pushes. `BindToProcess` needs no change.
- `DerivedTableVarNode.EmitStatement` returns the same kind of expression, built from its source node, when it holds a substitute and the mode is not `ForRemote`. Without this, anything that compiled the node's text again would silently lose the variant's filter.
- The new case in `InsertBeneathEngine` matches `TableIdentifierExpression` with `DerivedTableVarNode`. It emits the view's *source node* (`EmitMode.ForCopy`), inserts beneath that, and wraps the result with the identifier and `Modifiers` it was given. A view of a view needs nothing more, because the insertion recurses.

`KeepsDeviceSequence` needs no change: it walks `Nodes[0]`, which a `DerivedTableVarNode` has, and still sends whatever does not hold to the copy.

**Rejected.** Writing the view's expression in place of its name loses the rights check. Deferring the insertion until the view is resolved would compile each view twice, and gains nothing: the node's text already names the tables the plan resolved, inside an application transaction too.

## What the prototype showed

Built on 2026-12-25 on `9c95caae`, measured on SQL Server 2016 LocalDB in Debug, then removed. Old and new ran in one process with a different text for each, because a cached plan keeps the choice it made.

| 200,000 rows, `BigView` = `BIG add { Unsupp(V) B }` | Open and read one row | Update the current row |
|---|---|---|
| `BigView`, before | 7,165 ms | 7,291 ms |
| `BigView`, prototype | 4 ms | 2 ms |
| `BigView rename Main`, before | 7,670 ms | 7,842 ms |
| `BigView rename Main`, prototype | 4 ms | 1 ms |
| `BigView { K, B }`, before | 7,344 ms | not asked |
| `BigView { K, B }`, prototype | 4 ms | not asked |
| the same `add` written in place, prototype build | 4 ms | 1 ms |

- `ABrowseOverADeviceSequenceKeepsOneSequence` passed on SQL Server and on PostgreSQL 16. On SQL Server a trace showed that *a view*, *over* and both *over, on a nilable column* no longer took the copy, and that *a join* and *a range* still did.
- Also walked both ways and from every row, on SQL Server: a view of a view, a view ending in `over`, `remove`, `rename`, `adorn` or a left join, a view under a `rename`, a projection of a view, and a view with modifiers. Each kept one sequence, now the database's.
- Rights, with a user who had rights to the view and none to the table: the list opened on a new plan, on a cached plan another user had compiled, and on its own cached plan. A user with no right to the view was refused each time, on cached plans too.
- Update, delete and insert through the list, outside and inside an application transaction, gave the same rows as before in every case. So did reading a view that joins a table the transaction copies to one tagged `DAE.ShouldTranslate = 'False'`, directly and through another view. Only the order differed.

## Edge cases & interactions

- **The plan cache and rights.** The rights test below covers it. `BrowseNode.BindToProcess` binds each variant again, and the view's node in it does the checking.
- **Application transactions.** Inside one, a translated view reads copies held in memory, so the insertion does not arise. It does arise for a view over a table that is not translated. Covered by the measurements above; verify by inspection that name resolution is still the identifier's.
- **A view over a session table.** `bug-a-view-reads-the-callers-session-table` (backlog) will change how `DetermineDataType` compiles a view. Keep one compile call for the substitute and the view's own expression, so that fix reaches both.
- **A projection that removes duplicates**, an inner join, a range and a list in the reverse of the device's order go on taking the copy. By inspection; the probe walks the join, the range and the descending list.
- **View modifiers** (`V with { ... }`) must be carried onto the new expression. By inspection.
- **`ForRemote` emission** must stay a plain name: a client has no use for the substitute. By inspection.
- **A later variant that does not hold** raises an internal error in `CompileBrowseVariant` rather than answering wrongly. Unchanged.

## Tests

All in `DeviceBrowseProbe`, which both live device fixtures run.

- The existing questions cannot see this defect: the copy keeps one sequence too. Add a check that the list over the view, and over the projection, gives the *same* sequence as the list over the same expression written in place, `SequenceText where SequenceUnmapped(V)`. For the projection compare the key column alone. The copy gives D4's order and the device its own, so the check fails before the change on both servers, and it needs no expected order written down.
- Add questions for `remove` and for a view of a view.
- One rights case: a user with rights to the view and the device and none to the table opens the list after another user has compiled the same text, and a user without the right to the view is then refused. `OperatorOwnerLosesRightTest.RunCached` shows how to go through the plan cache.

Run `ABrowseOverADeviceSequenceKeepsOneSequence` and `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` in `LiveDeviceTest` and `LivePGSQLDeviceTest`, `OperatorOwnerLosesRightTest`, and the cursor fixtures that cover `OrderNodes.cs` (`CursorTest`). Two servers are needed: `DATAPHOR_TEST_MSSQL` and `DATAPHOR_TEST_PGSQL`, as `AGENTS.md` describes.

## TODO

- Add the expression class, the compiler case, and the substitute on `DerivedTableVarNode` with its `EmitStatement`.
- Add the three cases to `InsertBeneathEngine`. Rewrite the last paragraph of its remarks, which names this ticket, to say what still takes the copy.
- Extend `DeviceBrowseProbe` as above. If the number of live cases changes, correct the counts in `AGENTS.md`.
- `whose-answer-a-device-gives.md`, last bullet: add `over`, `remove` and a view to the operators the filter and sort go beneath, and take projection and view out of the list that is copied, leaving a projection that removes duplicates. The page has a 1,500-word limit (1,309 by `wc -w` on 2026-12-25).
- Amend the migration note that begins *A list over a SQL Server or PostgreSQL table keeps one order*. Its "Three kinds show D4's order instead" becomes an inner join, a range Dataphor evaluates, and a projection that removes duplicates. Its advice to move the condition out of the view or projection no longer applies. The page is about five words short of its 4,000-word limit, so the entry must not grow. The entry's key in `tools/docs-migration-notes/pages.tsv` is a hash of its `Change` cell and has to be recomputed.
- Read K72 in `known-defects.md` and correct it if the change makes it wrong.
- Run `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py`.
