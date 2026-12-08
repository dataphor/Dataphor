description: When an operator walks a list or a table using one of its own read-only parameters as the loop variable, and the caller passed a value it had just computed rather than a variable, the server keeps that picture or document for the rest of the session. The fix is to stop the call re-reading that parameter's slot on the way out, since nothing in the body can have changed it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/InstructionNode.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs, docs/architecture/operand-ownership.md, docs/migration-notes/extensions-engine/value-ownership.md
repro: verified
difficulty: medium
----
## The defect, measured

A `foreach` can name, as its loop variable, a variable the enclosing block already declared - including one of the enclosing operator's own parameters. Walking a parameter is nonsense code (the loop overwrites it, so the argument's value is discarded unread), but it compiles and runs, and for a parameter declared `const` it leaves one managed stream behind per call when the argument was *computed* rather than read out of a variable. A `Binary` or a `Graphic` is what an application stores a picture, a document or an attachment in, and the engine keeps each one in a managed stream it will not reclaim until the session ends.

Measured on `modernization` at `e2ba7aa3` with a clean tree, driving `dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries` and reading `StreamCount()` either side of each call:

| shape | streams left behind |
|---|---|
| `const` parameter walked by a list `foreach`, computed argument - `ZWalkConst(Binary('00FF'))` | **1** |
| `const` parameter walked by a list `foreach`, lent argument - `var LB := Binary('00FF'); ZWalkConst(LB)` | 0 |
| by-value (`in`) parameter walked by a list `foreach`, computed argument | 0 |
| `var` parameter walked by a list `foreach`, argument a variable | 0 |
| `const` parameter walked by the `foreach` **expression** form (`foreach AB in { ... } do 1`), computed argument | **1** |
| `const` row parameter walked by a **cursor** `foreach`, computed `row { 9 ID, Binary('00FF') B }` argument | **1** |
| the same cursor shape, lent argument (the row read out of a variable) | 0 |

So the defect is not confined to the list `foreach` the report used: every construct that lends a loop variable's slot and is reachable from the compiler reproduces it - `ForEachNode`'s list branch, `ForEachNode`'s cursor branch, and `ListForEachNode`, which is the expression form. `TableForEachNode` lends a slot the same way but nothing compiles to it today (`Compiler.CompileForEachExpression` carries a `TODO` saying so), so it cannot be measured separately; the fix is at the cleanup end and covers it regardless.

## Why it happens

Two rules meet at the slot the loop borrows, and each is right on its own.

A `foreach` leaves the slot it borrowed **nil**, on every path out. That is what makes the loop variable nil once the loop has finished, which is the documented behaviour and what a loop over a cursor has always done. It does not *release* what it displaces when the slot is a `const` operand's, and must not: `Compiler.LendForEachTarget` computes `releaseTarget = !wasBorrowed && !target.IsConstant`, and a const operand's symbol is constant, so the value displaced may be one a caller's variable lent to the call.

A call hands each operand slot's **current** value back to its own cleanup on the way out - the `finally` in `CallNode.InternalExecute` that fills `arguments` - and `InstructionNodeBase.CleanupOperand`'s `const` branch then releases that value unless the plan node that produced the argument says it only lent it. Handing back the slot's current value is what keeps an assignment in the body from being released twice: an assignment releases what it displaced itself, so the cleanup must see the replacement rather than the original.

Put together: the loop nulls the slot, the cleanup is handed nil, the `const` branch releases nil, and the computed value the call owned is released by nobody.

## The fix

**A const operand must not be handed back at all.** Its slot cannot be assigned to, so the value its cleanup needs is always the value the argument node produced - which is exactly what every other instruction node's cleanup already receives, since the unary, binary, ternary and n-ary execute shapes in `InstructionNode.cs` pass `arguments[index]` straight through and never re-read the stack. `CallNode` is the only shape that re-reads, and for `const` the re-read can only ever *lose* information: the slot's final value is either the value pushed (nothing in the body touched it) or nil (a `foreach` lent the slot and nulled it).

That a const operand's slot cannot be assigned to is enforced in two places, both at compile time: `AssignmentNode.DetermineDataType` raises `ConstantObjectCannotBeAssigned` for a constant symbol (`ImperativeNodes.cs:1644`), and the `var` branch of `InstructionNodeBase.DetermineDataType` raises `ConstantObjectCannotBePassedByReference` (`InstructionNode.cs:169`), so a const parameter cannot be handed to a nested call's `var` operand either. The only run-time writers of a slot at a *resolved variable location* are those two sites and the three `foreach` node families; everything else that pokes the stack writes offset 0 or a result offset inside its own window. So a lending `foreach` is the only thing that can change a const operand's slot, and it always leaves nil.

This is the first of the three shapes the fix stage weighed - the cleanup reading the value the call started with - and for `const` it needs no decision and no change to anything the body does, because the body cannot assign. It special-cases no loop: the guard is on the modifier, justified by a compile-time invariant. The other two shapes stay unbuilt: restoring what a borrowed slot displaced would change what a loop variable holds after the loop, which is D4-visible and recorded in `docs/migration-notes/d4-values.md`, and refusing `foreach` over a `const` parameter is a D4 language change. Neither is needed.

### The edit

In the hand-back loop in `CallNode.InternalExecute` (`ImperativeNodes.cs`, around line 1434), skip a const operand before the slot is read:

```csharp
for (int index = 0; index < Operator.Operands.Count; index++)
{
    if (Operator.Operands[index].Modifier == Modifier.Const)
        continue;

    object slotValue = program.Stack[...];
    ...
}
```

Putting the test first rather than in the `else` of the borrowed-copy branch is safe and reads better: a const operand is never in `borrowedCopies`, because `ReferencesABorrowedSlot` needs `StackReferenceNode.ReferencesBorrowedSlot`, which is set at exactly one site (`InstructionNode.cs:178`, the `var` branch). The variant actually measured was the narrower `else if (Operator.Operands[index].Modifier != Modifier.Const)`; the two are behaviourally identical for that reason, and the measurement below holds for either. With it applied, all seven shapes in the table above leave **0** streams behind, and the 37 tests matching `AssignmentValueOwnership` and `OperandOwnershipShapeTest` pass.

The comment block above the branch needs rewriting rather than extending: it currently opens "Hand each operand slot's value back ... Every operand, not just the var ones", which this change makes untrue. Say instead which modifiers are handed back and why `const` is not - that its slot cannot be assigned to, so the argument node's own answer is the whole of the ownership question, and that the only thing a body can do to that slot is a lending `foreach` nulling it, which is the orphan this closes.

Add a `NOTE:` at the same site for the half of the class that stays open: the hand-back exists for `in` and `var`, whose slots a body *can* write, and those two balance today only because a lending `foreach` releases what it displaces for them (`ForEachNode.ReleaseTargetBeforeLending`, which the compiler sets for exactly those slots). A future construct that lent an `in` or `var` operand's slot *without* releasing what it displaced would orphan that value the same way, and the new test's `in` shape is what would catch it.

## Tests

One new case in `tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs`, beside `AForEachOverAnOperandLeavesTheCallersValueAlone` (which covers the three modifiers with a *lent* argument), in that case's `Assert.Multiple` / `AssertShapeLeavesNoStreams` style. Call it for the computed argument - say `AForEachOverAConstOperandReleasesTheValueComputedForIt` - with five shapes:

- a by-value (`in`) operand with a computed argument. Balances today; it is what would catch a fix that over-reached into the modifiers whose hand-back is load-bearing.
- a `const` operand walked by a list `foreach`, computed argument. The defect.
- a `const` operand walked by the `foreach` expression form, computed argument. The defect in `ListForEachNode`.
- a `const` row operand walked by a cursor `foreach`, computed row argument. The defect in `ForEachNode`'s cursor branch, and the one shape over a row rather than a scalar.
- the same cursor shape with the row read out of a variable. Balances today; it is the loan, and what would catch a fix that started releasing a value the caller still owns.

Each shape should assert what the loop saw as well as the count, as the existing case does, so that a later change which balanced the count by not running the loop would still fail.

There is deliberately **no** `var` shape with a computed argument: a `var` argument must be a variable (`ConstantObjectCannotBePassedByReference`), so that shape does not exist. The fix stage's "the same three with a computed argument" was wrong on that point.

The fixture is 1,241 lines and 21 cases (`wc -l`, 2026-12-07), against the roughly 1,500 at which its own `NOTE:` says to split it along the three lines it names. One case keeps it under; do not split for this.

## Docs

**`docs/architecture/operand-ownership.md`** - the `const` bullet of *An operand's owner depends on its modifier and on its argument* owes the new rule: a const operand's cleanup reads the value the argument produced, not the slot's final value, because the slot cannot be assigned to and the only thing that can change it is a lending `foreach` nulling it. The `in` bullet carries the only statement of the hand-back ("CallNode hands the slot's current value back first..."), which is now a statement about `in` and `var` only, so the cheapest edit is to state the hand-back once and name `const` as the exception.

**The page has 9 words of headroom**: 1,491 words against the 1,500-word architecture cap, measured 2026-12-07 with `python tools/docs-size-check/check_size.py --limit 1480`. So this is a rewrite of those two bullets at roughly constant length, not an addition. Run the check after editing. If they genuinely cannot carry the rule within the cap, that is a page which has outgrown it and wants splitting along the seam already visible in it - the modifier rule, how a node says it is lending, and the nodes that owe the rule by hand - which is its own ticket rather than something to do inside this one; say so in the handoff instead of raising the cap.

**`docs/migration-notes/extensions-engine/value-ownership.md`** - one entry at the end, beside the six sibling ownership entries. That page is where the history of the const-operand rule is recorded, and each earlier hole in it (the `IfNil` copy, row equality, the uncalled-operand path) was written up there even where nothing changed for a D4 script. Nothing changes here for an application or for a custom C# extension: no public type or member moves, and the behaviour is confined to `CallNode`, which runs a D4 operator's body and which no extension subclasses. So the `Look for` cell takes the `nothing literal - <how to tell instead>` form - an application is affected only if it calls an operator whose body runs a `foreach` over one of its own `const` parameters - and the what-to-do cell says there is nothing to change. The page is 2,978 words against the 4,000-word migration-notes cap, so there is room. Run `python tools/docs-migration-notes/check_notes.py` after adding it.

No entry on `docs/migration-notes/d4-values.md`: the loop variable is nil after the loop either way, the call returns what it always did, and the value now released was unreachable.

## TODO

- Skip const operands in `CallNode.InternalExecute`'s hand-back loop, before the slot read, and rewrite the comment above the branch so that it states which modifiers are handed back and why const is not.
- Add the `NOTE:` at that site for the `in`/`var` half of the class that stays open, naming `ForEachNode.ReleaseTargetBeforeLending` as what keeps those two balanced today.
- Add the five-shape case to `AssignmentValueOwnershipOperandTest`, and a sentence for it in that fixture's summary comment, which indexes every case.
- Rewrite the `const` and `in` bullets of `docs/architecture/operand-ownership.md` at roughly constant length; run `python tools/docs-size-check/check_size.py`.
- Add the migration-notes entry to `docs/migration-notes/extensions-engine/value-ownership.md`; run `python tools/docs-migration-notes/check_notes.py`.
- `dotnet build Dataphor.slnx`, then the targeted run: `dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --filter "FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~OperandOwnershipShapeTest"` (37 tests before the new case, about 8 seconds). Name the filter in the handoff.
