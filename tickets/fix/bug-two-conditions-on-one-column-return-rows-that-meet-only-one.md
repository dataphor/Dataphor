description: Asking for rows with two conditions on the same column, such as "above 2 and above 4" or "equal to 2 and below 4", can return rows that meet only one of them, or fail with an error when one of the values compared with is missing.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/RestrictTables.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ScanTable.d4, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A range the engine reads along an order combines two conditions on one column wrongly

A restriction the engine evaluates itself, over a table in memory or over a database's table it does not hand to the database, is often answered by reading along an order from the start of the range to its end (`ScanTable`). It takes at most two conditions on a column and reduces them to those two ends. Where the two are not one lower and one upper bound, it keeps the wrong one.

## Measured

2026-12-25, `dataphor d4 run --in-process`, a table in `System.Temp` with `I : Integer { nil }` holding 1, 2, 2, 3, 4, 5 and three nils. Every ordered pair of `=`, `<`, `<=`, `>`, `>=` was asked with the values (2, 4), (4, 2) and (3, 3): 75 questions, 28 wrong. SQL Server 2016 LocalDB and PostgreSQL 16.2 give the same wrong rows where the engine evaluates the condition, as in `I < K[9].K and I <= K[4].K` with `K` a table in memory. Handed the whole condition (`I = 2 and I < 4`), both databases answer correctly.

| Condition | Rows returned, by `I` | Right answer |
|---|---|---|
| `I = 2 and I < 4` | 1, 2, 2, 3 | 2, 2 |
| `I = 4 and I > 2` | 3, 4, 5 | 4 |
| `I < 2 and I < 4` | 1, 2, 2, 3 | 1 |
| `I <= 4 and I <= 2` | 1, 2, 2, 3, 4 | 1, 2, 2 |
| `I > 2 and I > 4` | 3, 4, 5 | 5 |

A second fault is at the same place. With a variable `LN : Integer` that has no value, `I >= LN and I <= 4`, `I < LN and I < 4` and `I = LN and I < 4` all fail with *A nil was encountered where a value was expected*. `I < LN` alone returns no rows, which is right.

The fault is old. The engine as it was before `bug-a-cursor-over-an-outer-join-leaves-out-the-rows-with-no-match` got 32 of the 75 wrong.

## Where

`ScanTable.ResolveKeys` in `RestrictTables.cs`. Of two upper bounds it keeps the greater and of two lower bounds the lesser. Of an equality and a comparison it checks that they agree and then keeps the comparison. It compares the two values before it asks whether either has one. The comment above `DetermineIsScanable` in `RestrictNode.cs` states the same rules ("degrades to single condition with argument and instruction of the greater condition"), so it is wrong with the code. `RestrictNode.DetermineScanConditions` calls an equality with a comparison an open range, which gives it one end where it needs two.

## Expected

- Both conditions hold for every row returned, for every pair of comparisons, in either order of writing.
- A condition whose value is missing is met by no row, so the restriction returns none and raises nothing.
- The range still starts and ends at its bounds. Testing every row instead would be correct and slower.

## Worth knowing

One rule covers every pair: evaluate each condition's value, return no rows if one is missing, and narrow a lower and an upper bound by each condition in turn, an equality narrowing both. No rows qualify when the bounds cross, or meet with either of them exclusive. That would replace the case for each pair. `DetermineIsScanable` rewrites `<` and `>` as `<=` and `>=` where the type has `Pred` and `Succ`, so a type without them is needed to test exclusive bounds.

`ScanTable.d4` has single conditions and one-lower-one-upper pairs, and nothing for the pairs above.
