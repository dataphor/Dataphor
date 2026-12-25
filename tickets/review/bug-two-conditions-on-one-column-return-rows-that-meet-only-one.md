description: Asking for rows with two conditions on the same column, such as "above 2 and above 4" or "equal to 2 and below 4", returned rows that meet only one of them, or failed with an error when one of the values compared with was missing. Both are corrected.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/RestrictTables.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ScanTable.d4, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A range the engine reads along an order now meets every condition on a column

A restriction the engine evaluates itself is often answered by reading along an order from the start of a range to its end (`ScanTable`). It takes at most two conditions on a column. Every condition now narrows the range, whichever two they are and whichever is written first.

## What changed

- `ScanTable.ResolveKeys`: one loop replaces the separate cases. Each condition sets a lower bound, an upper bound, or both for an equality, and the tighter bound is kept. A missing value, or a range that ends before it starts, gives no rows. Values are compared by the order column's own sort, as the scan does, so opening a cursor no longer compiles a comparison.
- `RestrictNode.DetermineScanConditions`: an equality sets both ends of the range whatever is beside it, so an equality with a comparison is a *closed* condition. It was *open*, which gave the range one end.
- `RestrictNode.DetermineIsScanable`: the rewrite of `>` and `<` through an operator named `Succ` or `Pred` is deleted. No shipped type has either, and an application's own operator of that name changed the rows returned.
- The comments that stated the old rules are rewritten.

## A third fault, not in the original report

A range with both ends, written before an equality on another column, failed with *Index was outside the bounds of the array*: `I >= 2 and I <= 4 and X = 4`. The old code looked the two conditions up by their position in the scan order instead of by column. The new loop does not, so it is corrected too, and it has a line in the script, in K83 and in the migration note.

## Measured

2026-12-25, `dataphor d4 run --in-process`, before and after, on a table in `System.Temp` holding 1, 2, 2, 3, 4, 5 and two rows with no value. Each figure is wrong answers out of cases asked.

| Asked | Before | After |
|---|---|---|
| Every ordered pair of `=`, `<`, `<=`, `>`, `>=` with (2, 4), (4, 2) and (3, 3), `Integer` | 28 of 75 | 0 |
| The same over a `Decimal` column | 28 of 75 | 0 |
| The same over a column with a declared descending order | 28 of 75 | 0 |
| The same with an equality on the key beside the pair | 36 of 75 | 0 |
| Every ordered pair with one value missing | 42 of 50 | 0 |
| `I > 2` and `I < 4` with an application's `Succ` and `Pred` declared | 2 of 2 | 0 |

## Tests

Added to the coverage script `ScanTable`, after its existing lines, none of which changed. The new part fails on the old engine (*Next() returned an unexpected row*) and passes now. A script stops at its first failure, so that run proves the first new line only; the table above is the evidence for the others.

- an equality with a comparison, in both orders of writing, including two that contradict each other
- `TestBackwardsNavigable` over an equality with a comparison: the same rows walking both ways
- two upper bounds and two lower bounds, one pair over a `Decimal`
- equal values with one bound exclusive, in both orders, and with an equality
- a missing value written first and written second
- a range before an equality on another column (the third fault)
- `I > 2` with an application's `Succ` declared, which is dropped afterwards

`dotnet build Dataphor.slnx` is clean. Filters run on `tests/DAE.Server.Tests`, all passing:

- `Name=ScanTable|Name=Cursors`
- `Name=Sorts|Name=NodeOptimization|Name=SemiTables`
- `Name=TestSargabilityWithConversion|FullyQualifiedName~DeviceSupportedAlgorithmTest`
- `FullyQualifiedName~ParserRoundTripCorpusTest&Name~ScanTable`
- `FullyQualifiedName~.CursorTest`
- `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` in `LiveDeviceTest` (SQL Server LocalDB) and `LivePGSQLDeviceTest` (PostgreSQL 16.2)

The checks for the migration notes, page sizes, links and quoted source also pass.

## For the reviewer

- `DetermineIsScanable` lost its `Plan` parameter, which nothing in it uses now. It is a protected method of a public class, and no class in `src/`, `libraries/`, `samples/` or `tests/` derives from `RestrictNode`. It has no migration note. If that counts as a surface an extension uses, put the parameter back.
- The migration note's `Look for` cell has `where` as well as the `Succ` and `Pred` the ticket asked for, because an application affected by the main fault contains neither of those.
- The K61 `NOTE:` in `ResolveKeys` is reworded: with a condition missing for a column, it is now `CreateKeys` that throws, not the loop. That is from reading the code. Nothing reaches that state today, so it was not run.
- Not covered by a script line: a `String` pair and the descending order. The descending order was measured above. `String` was measured by the previous stage on the prototype, not again here.

## Out of scope, unchanged

- `DetermineIsScanable` still counts an equality with a comparison as the one range a scan may have, so `A = 1 and A < 5 and B < 5` tests every row. That is correct, and slower than it could be.
- `SeekTable` breaks the same rule about missing values. It has its own ticket, `bug-an-equality-with-a-missing-value-finds-the-row-with-a-nil`.
