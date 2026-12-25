description: A total, count or maximum taken over rows chosen by a variable gives a wrong answer, with no error, when the variable happens to have the same name as one the aggregate uses internally - "result" among them.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Compiling/Symbols.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-values.md, docs/modernization-plan/known-defects.md
difficulty: easy
repro: verified
severity: wrong-result
likelihood: normal-use
----
# Hide an aggregate's own names while its source is bound

In `Sum(I from (T where I >= X))` the name `X` should mean the caller's variable. Where the aggregate has a name `X` of its own, the source expression reads the aggregate's slot instead.

## Cause (confirmed by a trial fix)

An expression is compiled once, and then walked a second time to work out stack positions. `StackReferenceNode.InternalBindingTraversal` (`ImperativeNodes.cs`) does the second step by looking its name up again.

The compile is right: `Compiler.CompileCallExpression` and `AggregateNode.DetermineDataType` reserve the aggregate's slots with nameless symbols. The second walk is not. `AggregateCallNode.InternalBindingTraversal` (`AggregateNodes.cs`) opens a stack window, pushes the aggregate's slots with their names, and visits the source (`Nodes[0]`) with `AllowExtraWindowAccess` on, where the nearest symbol wins. Three kinds of name are in that window:

- `result`;
- the operands, named as the operator names them;
- every variable the initialization block declares, which the original ticket did not list. The shipped averages push `LCounter` from their C# initialization node, and an aggregate operator written in D4 pushes each `var` of its `initialization` block.

## The change

While `Nodes[0]` is visited, make every symbol in the aggregate's own window nameless, then put the originals back before the aggregation block (`Nodes[2]`) is visited. The slots must stay, or the positions come out wrong. The trial fix did this with two methods on `Symbols`, tried in a scratch copy and not left in the tree:

```csharp
// every symbol from Base up becomes new Symbol(String.Empty, dataType); returns what was there
internal Symbol[] HideWindow(Schema.IDataType dataType)
internal void RestoreWindow(Symbol[] hidden)
```

- Call `HideWindow(plan.DataTypes.SystemScalar)` just before `AllowExtraWindowAccess = true`, and `RestoreWindow` in the existing `finally`. `SystemScalar` is what the compile uses for these slots. A row type must not be kept: in a row context the lookup also searches the columns of a row-typed symbol.
- Work from `Base`, not `Count`: `Count` covers the whole stack once an enclosing aggregate has turned `AllowExtraWindowAccess` on.
- Restore the saved symbols whole, so that their flags survive.
- Nested aggregates need nothing more. The outer window stays hidden while the inner source is visited, and the inner blocks still see their own names, which are pushed later.
- Keep both methods `internal`; `Symbols` is public and an extension has no use for them.

`TableNode._symbols` is a copy of these symbols, taken during the same walk and used later to compile the emitted source text. With the change that copy is nameless too, which is what that text needs.

## Measured 2026-12-25

`dataphor d4 run --in-process`, Debug, table `T { I, K, key { I } }` holding `(1,1) (2,1) (3,2)`, every variable equal to 2. `D4Sum` is an aggregate operator written in D4 with operand `AItem` and `var LTotal` in its initialization block.

| Expression | At HEAD | With the trial fix |
|---|---|---|
| operator body: `result := 2; result := Count(T where I >= result)` | 3 | 2 |
| operator body: `result := 2; result := Sum(I from (T where I >= result))` | nil | 5 |
| `Sum(I from (T where I >= L))` (control) | 5 | 5 |
| `Sum(I from (T where I >= AValue))` | nil | 5 |
| `Sum(J from (T add { I + AValue J }))` | nil | 12 |
| `D4Sum(I from (T where I >= AItem))` | 0 | 5 |
| `D4Sum(I from (T where I >= LTotal))` | 6 | 5 |
| `Avg(I from (T where I >= LCounter))` | 2 | 2.5 |
| `Sum(I from (T where I >= Count(T where I >= AValue)))` | 6 | 5 |
| `Sum(I from (T where (I >= Count(T where I >= AValue)) and (I >= AValue)))` | nil | 5 |
| `Count((T where I >= AValue) group by { K } add { Sum(I) S } where S >= 2)` | 0 | 2 |

Over a table on SQL Server LocalDB, the same expressions the device runs failed instead of answering wrongly, in a Debug build: `Sum(I from (LT where I >= AValue))` and `Count(LT where I >= result)` raised *Stack index out of range*, as did the same aggregate used in a restriction. All answer correctly with the trial fix. The device takes the parameter's position from the same node, so no device change is needed. A Release build leaves that range check out, so what it does there was not measured.

The scripts `AggregateOperators`, `Aggregates`, `LongAggregates` and `SerializationAggregateOperators`, run through the same program, all completed both at HEAD and with the trial fix.

## The other nodes that push names

The original ticket asked whether any other node does this. From reading the binding walks:

- `foreach` and list `foreach` visit the source before pushing the loop variable; `CallNode` visits the arguments before pushing the operands; a variable declaration visits its initial value under a nameless symbol. All correct.
- The list search nodes push `AValue` and `ACompareValue`, and then visit only a comparison the compiler built from those two names.
- `group by ... add` with a caller's variable named like a renamed column was run and answered correctly.
- Compiling an emitted expression again at run time does have a defect of this family, with a different cause and site: `bug-an-update-can-read-a-column-in-place-of-a-variable-of-that-name`, filed in `fix/`.

The nodes that push `left`, `right` or an unnamed row (join, restrict, extend and similar) push the same thing when they compile, as far as was read; they were not each tested.

## TODO

- Add the two methods to `Symbols` and use them in `AggregateCallNode.InternalBindingTraversal`, with a short comment saying why the slots stay and the names go. Both files use CRLF; `Symbols.cs` has a byte-order mark and `AggregateNodes.cs` has none.
- Add a coverage script (for example `AggregateSourceNames.d4`) holding the table above as assertions, with a `pass` entry in `coverage-manifest.json`, in ordinal order. Show that it fails without the change. Include the control, the D4-written aggregate, `LCounter`, the nested case and the `group` case.
- Add the `K86` row to `docs/modernization-plan/known-defects.md`.
- Add a migration note to `docs/migration-notes/d4-values.md` (3,329 of 4,000 words; `d4-language.md` is full at 3,977): an operator that relied on the wrong answer now gets a different one. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build `Dataphor.slnx`, then run with filters: the new script, `AggregateOperators`, `Aggregates`, `LongAggregates`, `SerializationAggregateOperators`, `AggregateOperatorRecompile`, `DeferredOperandTest` and the two device translation golden fixtures. `AggregateOperatorRecompile` was not run against the trial fix.
