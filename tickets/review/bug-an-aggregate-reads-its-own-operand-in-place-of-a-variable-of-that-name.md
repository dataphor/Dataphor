description: A total, count or maximum taken over rows chosen by a variable gave a wrong answer, with no error, when the variable had the same name as one the aggregate uses internally; it now uses the caller's variable.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Compiling/Symbols.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/AggregateSourceNames.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan/known-defects.md
difficulty: easy
repro: verified
severity: wrong-result
likelihood: normal-use
----
# Hide an aggregate's own names while its source is bound

In `Sum(I from (T where I >= X))`, `X` is the caller's variable. Where the aggregate had a name `X` of its own (`result`, an operand, or a variable of its initialization block), the walk that works out stack positions found the aggregate's slot instead, although the compile had resolved the name correctly.

## What changed

- `Symbols` has two new `internal` methods. `HideWindow(dataType)` replaces each symbol from the window's base up with a nameless one of the given type and returns the originals; `RestoreWindow(hidden)` puts them back.
- `AggregateCallNode.InternalBindingTraversal` hides its window just before it visits the source (`Nodes[0]`), and restores it in the existing `finally`, before the aggregation block is visited. The slots stay, because the positions in the source count them.
- `K86` in `known-defects.md`, and an entry in `d4-values.md` with its line in `pages.tsv`.

## Test added

`AggregateSourceNames.d4` (manifest status `pass`) is the reproduction. It holds every row of the fix stage's table: `result` with `Count` and `Sum`, a control whose name matches nothing, the operand `AValue` in a restriction and in a computed column, two nested shapes, a `group by`, the operand and block variable of a D4-written aggregate, and `LCounter` with `Avg`. With `HideWindow` disabled and everything else in place it failed on its first case, *Count by result answered 3, not 2*. The script stops at its first failure, so the other cases were not individually seen to fail in script form; the fix stage measured each of them, except the control, wrong before the change.

## Run

`dotnet build Dataphor.slnx` (Debug): 0 errors. Then one filtered run of `tests/DAE.Server.Tests`, 40 passed, exit code 0:

- `Name=` `AggregateSourceNames`, `AggregateOperators`, `Aggregates`, `LongAggregates`, `SerializationAggregateOperators`, `AggregateOperatorRecompile`;
- `FullyQualifiedName~` `DeferredOperandTest` and `DeviceTranslationGoldenTests` (both devices);
- the `ParserRoundTripCorpusTest` case of the new script, which also passed when run alone.

`check_notes.py`, `check_size.py`, `check_links.py docs` and `check_paths.py` report no errors.

By hand, `dataphor d4 run --in-process` over a table on SQL Server 2016 LocalDB: `Sum(I from (LT where I >= AValue))` answered 5, `Count(LT where I >= result)` in an operator 2, and `Count(LT where I >= Count(LT where I >= AValue))` 2. The fix stage saw cases of these kinds fail with *Stack index out of range*. The database was dropped afterwards.

## Gaps

- No automated test covers the SQL device case; the run above was by hand. The device takes the position from the same node, so the coverage script exercises the same code. PostgreSQL was not run.
- A Release build was neither built nor run.
- The other nodes that push names were read by the fix stage, not each tested. The related defect in expressions compiled again at run time is `bug-an-update-can-read-a-column-in-place-of-a-variable-of-that-name`, in `fix/`.
