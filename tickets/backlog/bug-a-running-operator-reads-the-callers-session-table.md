description: An operator stored in the catalog can read or check the wrong rows while it is running, when the person calling it has a temporary session table with the same name as the table the operator uses. A cursor in the operator then walks the caller's temporary table, with no error.
prereq: bug-an-operator-is-recompiled-with-its-callers-names
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Compiling/Plan.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: It needs a session table with the same name and library as a stored table that an operator reads through a cursor, the code that does it is original, and the fix has to make a compiled plan remember whether it belongs to a stored object.
----
# A running operator reads the caller's session table

## What happens

A session table hides a stored table of the same name in the session that created it. A stored operator may not refer to a session table, and since `bug-an-operator-is-recompiled-with-its-callers-names` its text is compiled without looking at any. But some statements are written and compiled later, while the operator runs, and those still look at the caller's session tables first.

Measured 2026-12-24 with `dataphor d4 run --in-process`, before and after that ticket's change, with the same result. The stored table `QTab { ID, V, key { ID } }` holds the rows 10, 11 and 12, and the caller has a session table `QTab` with the same columns and the rows 1 and 2.

| The stored operator | Without the session table | With it |
|---|---|---|
| opens `cursor(QTab browse by { ID } capabilities { navigable, backwardsnavigable, searchable })` and walks it | reads 10, 11, 12 | **reads 1, 2** |
| opens `cursor(QTab capabilities { navigable, updateable } type static)` and updates the first row | updates it | refused: "Optimistic concurrency check failed. Row could not be located for concurrency check." |

## Cause

Both build a statement from the compiled plan, by emitting it as D4, and compile that in a new plan made from the running process, which answers from the session:

- `BrowseNode.CompileBrowseVariant` (`OrderNodes.cs`), for each direction and starting point a browse cursor is asked for.
- `TableNode.CompileSelectNode` (`TableNode.cs`), for the row an optimistic concurrency check compares with.

`EnsureLeftSelectNode` and `EnsureRightSelectNode` in `JoinNodes.cs` do the same with the running program's plan. That was read in the code and not tried.

The emitted statement names the stored table in full (`.General.QTab`), which does not help, because a session table is registered under the same full name.

## Expected behaviour

What a stored operator reads does not depend on the session tables or session operators of whoever calls it. A cursor that the session's own statement opens on a session table goes on reading that session table.

## What to know before designing it

- `Plan.PushStoredObjectContext` hides the session's objects from a compile. It cannot simply be pushed at these sites: they also run for a session's own statements, and there the emitted text names a session table by its session name (`TableVarNode.EmitStatement`), so it would no longer be found. Either the plan node has to know that it belongs to a stored object, or the emitted text has to name a session table by its catalog name.
- `create operator` compiles the body before the operator is stored and does not use that context, so a node cannot learn this from the context alone.
- `bug-a-view-reads-the-callers-session-table` is the same search order at a different site, where a view is expanded while the caller's query is compiled.
