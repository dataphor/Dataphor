description: A total, count or maximum taken over rows chosen by a variable gives a wrong answer, with no error, when the variable happens to have the same name as one the aggregate uses internally - "result" among them.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Compiling/Compiler.cs
repro: verified
severity: wrong-result
likelihood: normal-use
----
# An aggregate's source reads the aggregate's own operand or result

In `Sum(I from (T where I >= X))` the name `X` should mean the caller's variable. Where `X` is `result`, or is the name the aggregate operator gives its own operand (`AValue` in most of the shipped ones), the expression reads the aggregate's own slot instead. That slot is empty, or holds the value from the row before, so the answer is wrong and nothing is reported.

`result` is the name to worry about: it is what every D4 operator body assigns its answer to, so an operator that builds an answer in steps and then uses it to choose rows for an aggregate meets this.

## Measured 2026-12-25

Engine only, with no device, by `dataphor d4 run --in-process`. The answers were the same before and after the change of `bug-a-deferred-text-column-cannot-be-read-by-the-engine`, which met this and does not touch how names are bound.

In an operator body, over the rows 1, 2 and 3:

| Expression | Expected | Got |
|---|---|---|
| `result := 2; result := Count(... where I >= result)` | 2 | 3 |
| `result := 2; result := Sum(I from (... where I >= result))` | 5 | nil |
| `var L : Integer := 2; result := Sum(I from (... where I >= L))` | 5 | 5 |

In a block with two variables of the same value, one named `LV` and one `AValue`:

| Expression | With `LV` | With `AValue` |
|---|---|---|
| `Max(S from table { row { 1 ID, LV S } })` | `cafe` | nil |
| `Max(S from (... where S = LV))` | `cafe` | nil |
| `Sum(I from ... where I = LV)` | 2 | nil |
| `Sum(J from ... add { I + LV J })` | not run; 12 is right | nil |
| `... where I = LV group add { Sum(I) S } where S = 2` | 1 row | 0 rows |
| `Count(... where S = LV)` | 1 | 1 (`Count` has no operand to confuse it with) |

## Where it comes from

Read from the code, not proved. `AggregateCallNode.InternalBindingTraversal` (`AggregateNodes.cs`) pushes a symbol named `result` and one per operand, named as the operator names it, and visits the source expression with those in scope. The source has already been compiled with the caller's names; this second pass works out stack positions again, and `StackReferenceNode` does that by looking its identifier up by name, so it finds the nearer symbol. The slots have to be on the symbol stack for the positions to come out right, but the source has no use for their names. `Compiler.cs` already pushes nameless symbols elsewhere for that reason.

## Expected behaviour

A name in the source of an aggregate means what it means outside the aggregate, whatever the aggregate operator calls its operands and whether or not the caller has a variable called `result`. An aggregate operator written in D4 still sees its own operand and `result` in its initialization, aggregation and finalization blocks. The same question should be asked of the other nodes that push named symbols and then visit an expression the caller wrote.
