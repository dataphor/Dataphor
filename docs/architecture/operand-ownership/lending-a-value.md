# How a node says it is lending

How a plan node is asked whether it will hand over the value it already holds rather than a copy, which nodes can answer yes, and the engine's own nodes that owe the rule by hand. Part of the [Dataphor architecture](../../architecture.md); who owns an operand's value by modifier, and the invariant this page rests on - a node lends only when it was asked, and only the `const` branch asks - are on the parent page, [operand-ownership.md](../operand-ownership.md).

Two virtuals on `PlanNode` (`src/engine/DAE/Runtime.Instructions/PlanNode.cs`):

- `SetByReference()` asks the node to return its value by reference rather than a copy, and answers whether it will.
- `ReturnsByReference` answers, afterwards, whether it does.

The const branch of `InstructionNodeBase.DetermineDataType` asks, once, while the call is compiled; `CleanupOperand` reads the answer back off the same node at run time and releases the value unless the node lent it. The store and the release therefore read one flag on one object. The question reaches whichever node is in the operand slot when asked, so a node that rewrites its own arguments must ask after the rewrite: ask first and the grant stays on the node underneath, where a consumer interposed later releases a value it was only lent (`bug-row-equality-change-breaks-implicitconversions`).

The nodes that can lend are the three that have something to lend: `StackReferenceNode` (a variable), `StackColumnReferenceNode` (a column of a row-typed variable) and `ExtractColumnNode` (`LR.B`, a column read out of a row). The third lends only when the row it reads from outlives the call - a source row the node disposes on its way out owns its column values, so lending one would hand back a value released before it could be read. `IndexerNode` (a list element) overrides `ReturnsByReference` but deliberately has no `SetByReference`: nothing asks it, so it always copies, and the override is there so that whoever changes that meets this rule rather than a silent leak.

A node that overrides `InternalExecute(Program)` is never reached by `CleanupOperand` and owes the rule itself. Most such nodes are table nodes, where that entry point is simply how a cursor is returned and no operand modifiers are in play. The set to know about is the twelve that are operator nodes, and it is checked rather than counted: `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs` reflects every non-table `InstructionNodeBase` declaring that method and compares the set with a checked-in list of seventeen - the twelve plus the five shapes that declare it. Three derive from `InstructionNodeBase` directly (`ExistsNode`, `TableToListNode`, `IfNilNode`); the other nine re-override the entry point from one of the five shapes, which skips that shape's own `CleanupOperand` while the node still reads as an ordinary instruction node, and are the dangerous ones - the hand count got them wrong once already. The guard reads the engine assembly only; the three nodes of this shape outside it - `InsertNode`, `CopyNode` and `CopyTablesNode` in `libraries/System.Integration` - have nothing stream-backed to release, and the fixture's `NOTE:` says when to widen it.

There are two halves to get right - reach `base.DetermineDataType`, so the question is asked, then release what the answer says this node owns - and a node of this shape can miss either. `IfNilNode` missed both in turn. The release half: it copied the argument it chose and released nothing where that argument was the call's own - one stream for the life of the session on every call over a computed `Binary` or `Graphic` (`bug-ifnil-leaks-the-value-it-copies`); it now reads `ReturnsByReference` off the node it chose. The order half: it asked before rewriting its own arguments, so a row conversion interposed afterwards destroyed the row in the variable it was lent; it now asks last, like the comparison nodes below (`bug-row-equality-change-breaks-implicitconversions`).

`RowEqualNode` and `CompoundScalarEqualNode` missed **both** halves (`bug-row-equality-leaks-the-rows-it-compares`): neither argument node was asked and neither copy released - a stream per stream-backed column per side on every comparison. Both now ask - after their own rewrite - and release each argument whose node answers `ReturnsByReference` false, raise path included. The generic-row branch hands the comparison it plans at run time a lending `ValueNode` subclass; a `NOTE:` there says why `ValueNode` itself does not lend. The rest of the set is sound: `ExistsNode` and `TableToListNode` dispose the cursor they opened; the table comparisons' operands are `in`, both cursors disposed; and the row extend node is compiled from expressions, with no operand modifiers to honour.

Skipping `base.DetermineDataType` *without* overriding the execute entry point costs a copy, not a stream: the argument node was never asked, so it copied, and the shape's own `CleanupOperand` releases the copy - list equality and `IndexOf` over a `list(Binary)` measured nought streams left behind. That is why the guard is one list and not two.

## Where to look

| Concern | Code |
|---|---|
| The lending question | `src/engine/DAE/Runtime.Instructions/PlanNode.cs` (`SetByReference`, `ReturnsByReference`) |
| Where it is asked, and where the answer is read back | `src/engine/DAE/Runtime.Instructions/InstructionNode.cs` (`DetermineDataType`, `CleanupOperand`) |
| The checked list of nodes that owe the rule by hand | `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs` |
