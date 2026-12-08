description: When a single call is handed the same variable twice, and at least one of the two places it lands can be written to by the called routine, the server keeps one block of memory for the rest of the session. A picture or a document held in such a variable is what that memory is.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/InstructionNode.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs
repro: verified
severity: edge-case
likelihood: contrived
tradeoffs: The shape is one almost no application writes - the same variable handed to two by-reference operands of one call does nothing a sane caller wants, and the existing test for it asserts only that such a call still runs - so a maintainer may reasonably weigh one leaked value per such call against touching the write-back rule that every other call depends on.
----
## What leaks, measured

A call may be handed the same variable twice, once for each of two operands, where at least one of the two is by-reference (`var`) - so the argument compiles to a stack reference that the call marks by-reference, and `CallNode.ReferencesAnEarlierOperandsSlot` sees the repeat and gives the later operand a copy of its own, so that each of the callee's slots owns a distinct value.

Nothing on the way out accounts for that copy. Measured on `modernization` at `8f92c407` plus the fix of `bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument`, driving `dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries` and reading `StreamCount()` either side of each call:

| shape | streams left behind |
|---|---|
| `F(var AB : Binary, var AC : Binary)`, body assigns both, called `F(var LB, var LB)` | **1** |
| the same two operands, body only reads them | **1** |
| `F(var AB : Binary, const AC : Binary)`, body assigns the `var` one, called `F(var LB, LB)` | **1** |
| the same two operands, body only reads them | **1** |
| `F(const AB : Binary, const AC : Binary)`, called `F(LB, LB)` | 0 |

The all-`const` shape balances because no copy is taken for it: `ReferencesAnEarlierOperandsSlot` needs one of the two operands to be `var`, so two `const` operands simply share the value the caller's variable lent, and neither releases it. That shape is the one the existing test `TheSameVariablePassedTwiceToConstParametersLeavesNoStreamBehind` covers.

## Why, and what the one site is

The copy is taken in one place - the `else if (ReferencesAnEarlierOperandsSlot(index))` arm of the push loop in `CallNode.InternalExecute` - and recorded nowhere. Its sibling arm, which copies when the caller's slot holds a value it does not own, records every copy it takes in a `borrowedCopies` array that the call's own `finally` then reconciles. This arm has no such record, so whichever of the two values ends up unreferenced is unreferenced by nobody:

- **Two `var` operands.** `CleanupOperand`'s `var` branch writes each operand's final value back to the caller's slot with a plain `Poke`, deliberately - it is an ownership return, not a replacement, so releasing what it displaces would be a second release on the ordinary path. With both operands naming one slot, the second write-back displaces the first operand's value without releasing it. "The last write-back still wins" is the recorded design of this shape; what was never counted is that the loser is orphaned.
- **A `var` operand and a `const` one.** The `const` operand gets the copy, and its cleanup consults the node that produced the argument rather than the value: a stack reference lends, so the branch releases nothing, and the copy nothing else names is orphaned.

Two mechanisms, one decision: the push loop creates values the way out does not account for. The fix worth making is at that level rather than at either symptom - every copy the push loop takes lands in one record that the `finally` must settle, so a copy with no owner stops being representable - with the two measured shapes as its evidence and its tests.

## What a fix has to preserve

- `F(var LB, var LB)` must go on running and must leave the caller's variable holding the *last* operand's value. `TheSameVariablePassedTwiceByReferenceStillRuns` pins that, and asserts on the value and on the call completing rather than on the count, precisely because the count was known not to balance.
- The `var` write-back must stay a plain `Poke` on the ordinary single-operand path, or the value an assignment in the body already released is released twice.
- A `const` operand's cleanup must go on reading the argument node's answer rather than the slot (`bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument`), so a caller's own value is never released by the callee.

## Reproducing it

Any `Binary` or `Graphic` variable shows it, because those are the two types the engine keeps in a managed stream. Read `Diagnostics.StreamCount()` before and after a block that declares such a variable and passes it twice to one call; the count comes back one higher per call. The three value-ownership fixtures under `tests/DAE.Server.Tests` are where a case belongs, beside the two existing passed-twice cases in `AssignmentValueOwnershipOperandTest`.
