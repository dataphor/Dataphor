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

- `ScanTable.ResolveKeys`: one loop works out a lower and an upper bound for each column and keeps the tighter of two. A missing value, or a range that ends before it starts, gives no rows.
- `RestrictNode.DetermineScanConditions`: an equality sets both ends of the range, whatever is beside it.
- `RestrictNode.DetermineIsScanable`: the rewrite of `>` and `<` through an operator named `Succ` or `Pred` is gone. No shipped type has either, and an application's own operator of that name changed the rows returned.
- A range with both ends, written before an equality on another column (`I >= 2 and I <= 4 and X = 4`), failed with an index error and now works.

The defect is K83 in `docs/modernization-plan/known-defects.md`, the migration note is in `comparing-and-ordering-values.md`, and the coverage script `ScanTable` reproduces the faults.

## Review findings

**Checked by reading**

- Bounds and exclusivity: equal values with one exclusive, an equality beside each comparison, and the range column being the last one that has a condition, which is what makes the one exclusive flag per end enough. Correct.
- The entry that steps over rows with no value (`MayScanNils`) is kept when a column has only upper bounds. Correct.
- More conditions now end in "no rows" where they failed before, so the cursor operations over such a range matter. First, last, next, prior, find, reset, refresh and close all allow for a source that was never opened.
- The seek that falls back to a scan (K61) still gets its closed conditions. Correct.
- Documents: the only pages that describe this behaviour are K83 and the migration note, and both match the code. No architecture page or user guide states the old rules.

**Checked by running, beyond what the implement stage measured**

`dataphor d4 run --in-process`, 2026-12-25, over seven rows, duplicates and a nil included. Each case went through `TestNavigable` and `TestSearchable`, against the expected rows in order.

| Asked | Wrong |
|---|---|
| Every ordered pair of comparisons with (2nd, 4th), (4th, 2nd) and equal values, `String` column (the implement stage left this out) | 0 of 75 |
| The same over a `Decimal`, with an equality on a third column written between the two conditions, and declared orders that include a descending column | 0 of 75 |

A copy of the first run with one expected answer made wrong on purpose reported exactly that case.

A comparison that raises an error while the cursor opens was also tried, because `CompareKeyValues` removes its two values from the stack only on success and now runs at that point. The error was caught by `try ... except` and the program's variables were intact afterwards, so nothing was changed.

**Fixed here (minor)**

- `RestrictNode`: a `TODO` said `OpenConditionsUseFirstKey` fails with several open conditions. There can be only one, so the comment now says why.
- `RestrictNode.DetermineScanConditions`, a private method, lost its unused `plan` parameter.

**Major findings, new tickets:** none. The one related fault, `SeekTable` matching a nil, already has `bug-an-equality-with-a-missing-value-finds-the-row-with-a-nil`.

**Tripwires:** none new. The existing `NOTE:`s in `ResolveKeys` still hold.

**Judged and left**

- `DetermineIsScanable` losing its `Plan` parameter needs no migration note: it is protected and not virtual, and nothing in the repository derives from `RestrictNode`.
- The new script lines each cover a different pair or order of writing, so none was cut and none added.

**Tests run**, once, after the two edits and a clean `dotnet build Dataphor.slnx` (0 errors), on `tests/DAE.Server.Tests`. All passed, with exit code 0:

- Coverage scripts for ranges, orders and cursors: `ScanTable`, `Cursors`, `Browse`, `Orders`, `Sorts`, `CursorLibrary`, `CursorOpenFailure` (7).
- Coverage scripts for restrictions inside other work: `NodeOptimization`, `SemiTables`, `TestSargabilityWithConversion`, `JoinKeyInference`, `Tables`, `TableLibrary`, `Exists`, `Explode`, `TestGH37` (9); `ViewUpdatability`, `Views`, `KeyAffectingUpdate`, `DML`, `ApplicationTransactions`, `References`, `Devices`, `NilLibrary`, `Conditionals`, `ImplicitConversions` (10).
- Fixtures `DeviceSupportedAlgorithmTest`, `CursorTest`, `TableOpenFailureTest`, `ApplicationTransactionTest`, `ComparisonRewriteTerminationTest`, and the parser round trip of `ScanTable` (20).
- `LiveDeviceTest` on SQL Server LocalDB (28 passed) and `LivePGSQLDeviceTest` on PostgreSQL 16 (37 passed), because the engine also reads ranges over a device's rows. The corpus case of each reports as Skipped by design.

The checks for migration notes, page sizes, links, D4 examples, quoted source and path hygiene pass.
