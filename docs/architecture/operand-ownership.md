# Operand ownership

Who owns the value handed to a call's operand, and how the caller and the node that produced the argument agree about which of them releases it. The other half of [value lifetime](value-lifetime.md), which covers a value sitting in a stack slot, a row or a list. Part of the [Dataphor architecture](../architecture.md).

## An operand's owner depends on its modifier and on its argument

A call's arguments are evaluated by the caller, pushed into the callee's slots by `CallNode`, then cleaned up by `InstructionNodeBase.CleanupOperand`, which reads the operand's modifier:

- `var` - the callee's slot is an alias of a caller's slot. Nothing is copied and nothing is released; the cleanup writes the slot's final value back with a plain `Poke`, because the caller's slot already owned it. That write-back runs on every exit path, including a `raise`, so the caller sees the callee's last assignment either way. The cleanup releases nothing, but the body can, and does: an assignment to a `var` parameter - or a `foreach` over it - releases what the slot held, and the write-back then hands the caller the replacement. That is right only while the caller's slot owns the value it passed, so **a `var` operand whose argument names a slot holding a value that slot does not own is copied for the call** (`CallNode.ReferencesABorrowedSlot`) - a `foreach` loop variable, which the loop lends the row or element the iterator owns and goes on reading ([value-lifetime.md](value-lifetime.md)). The callee's slot then owns its value, and the invariant at the foot of this page holds for `var` as it does for everything else.

  A callee cannot make that decision - an operator is compiled once, independently of its call sites - so the call site makes it, from the one fact only it has: the compiler's mark on the caller's symbol (`Symbol.IsBorrowed`), read in the `var` branch of `InstructionNodeBase.DetermineDataType` and carried on the `StackReferenceNode` that argument compiled to. `CallNode` reconciles each such operand on the way out: where the slot still holds the copy, the body never wrote to the operand, so the copy is the call's to release and the write-back stores the caller's own value back into its slot, a no-op. Where the body did write, it released the copy itself and the slot's final value is the operator's output, which the caller's loop variable then holds until the next plain store into that slot - the loop's own, at the top of the next turn, which stores the next element over a list and the loop's one row over a cursor. That last write-back leaks one value, because that store displaces it without releasing it; it is the same accepted tradeoff as a direct assignment to a loop variable, measured equal to it, and recorded on the borrowed branch of `AssignmentNode`.
- `in` - the callee's slot holds a value of its own, which the cleanup releases. `CallNode` hands an `in` or `var` operand's slot value back first, so a body's own assignment released the value it displaced and the cleanup releases the replacement.
- `const` - its slot cannot be assigned to (the compiler makes its symbol constant), so nothing is handed back and whether the call owns the value is the argument node's answer, not the modifier's. Handing it back lost that answer where a `foreach` lent the slot and nulled it (`bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument`).

Only the node that produced the argument knows whether it already holds the value - a stack slot's, or a column of a row in one - or computed one nothing else holds, and the difference matters on nearly every call: the compiler promotes a by-value operand the body never assigns to to `const` (`Compiler.CompileOperatorBlock`), and every comparison, conversion, selector and property accessor generated for a scalar type declares `const` outright.

An argument that raises leaves the call unmade, and `ReleaseUncalledOperand` is that path's own rule: release the values the call owns among the arguments already evaluated, and leave every `var` operand alone - there is no callee value to write back, and writing one would run the type's constraints while an error unwinds.

**How a node says it is lending has a page of its own.** The two virtuals a consumer asks through, which three nodes can answer yes, and the engine's own nodes that owe the rule by hand because they override the execute entry point: [operand-ownership/lending-a-value.md](operand-ownership/lending-a-value.md).

**The invariant worth stating plainly: a node lends only when it was asked, and only the `const` branch asks.** Everything else that receives a value - a variable, a row selector, a list, a by-value operand - therefore owns what it is given, which is why `CleanupOperand` can release an `in` operand's value unconditionally and why an assignment can release what it displaces.

## A value a device has not fetched yet

A device can put a handle (`StreamID`) in a row in place of a value it reads only when asked, for a column tagged `Storage.Deferred`. An operator written in C# casts its argument to the native type, so the four instruction-node shapes read the value first (`InstructionNodeBase.ReadOperand`, over `DataValue.ReadDeferred`), and an aggregate whose aggregation is a C# class does the same for its columns. The operand's declared type decides: one declared `generic`, or of a type whose native form is a byte array, is given the handle, because those operators accept one and `IsNil` needs nothing fetched. A node that ignores an operand or passes it on says so through `ReadsOperand`, as `CallNode` does for every operand of a D4 operator.

The handle remains the argument. `CleanupOperand` is given it and not the value, because the handle is what the call may own; the value read from it needs no release. A `var` operand keeps its handle, since the write-back would otherwise replace the caller's.

A SQL device meets the same handle when a value is sent to the database, and reads it in `SQLScalarType.ParameterFromScalar`. `SQLDeviceSession.PrepareSQLParameters` evaluates plan nodes for a statement's parameters, outside any call, so it applies the `const` rule itself: it releases what a node gave it unless the node only lent it.

## Where to look

| Concern | Code |
|---|---|
| Operand cleanup, by modifier | `src/engine/DAE/Runtime.Instructions/InstructionNode.cs` (`CleanupOperand`) |
| Reading a value a device has not fetched yet | `src/engine/DAE/Runtime.Data/DataValue.cs` (`ReadDeferred`) |
| Operand slots and the result slot of a call | `src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs` (`CallNode`) |
