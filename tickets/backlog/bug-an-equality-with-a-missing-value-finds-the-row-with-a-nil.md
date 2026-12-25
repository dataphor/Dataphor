description: Looking a row up by all the columns of its key, when one of the values asked for is missing, returns the row that has nothing in that column, although a comparison with a missing value should match no row.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/RestrictTables.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs
difficulty: medium
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: It needs a key with a nilable column, a missing value and an equality on every key column, and correcting it changes the lookup that joins, references and views share.
----
# An equality with a missing value finds the row with a nil

A restriction with an equality on every column of a key is answered by one lookup (`SeekTable`). If some of the values are missing, the lookup still runs with nils in their place, and it finds the row that has nils there.

## Measured

2026-12-25, `dataphor d4 run --in-process`, a table `TK` in `System.Temp` with `A` and `B` nilable, `key { A, B }`, and the rows (1, 1) and (1, nil). `LN : Integer` has no value.

| Expression | Rows |
|---|---|
| `TK where A = 1 and B = LN` | 1, the row with no `B` |
| `TK where (A = 1 and B = LN) or V = 99`, which tests every row | 0, which is right |

The same condition gives two answers, depending only on which algorithm the compiler picks. With every value missing the answer is 0, even where the table has a row whose whole key is nil.

## Where

`SeekTable.InternalOpen` counts the values it has and gives up only when there are none. `InternalReset` searches again without that check, so from reading the code (not run) a reset would find a row whose whole key is nil.

## Expected

A restriction an application writes returns the same rows whichever algorithm answers it, so a missing value matches nothing.

## Worth knowing

The engine builds the same plain comparison for lookups of its own (`Compiler.BuildKeyEqualExpression`), in joins, references and changes made through views. Some may find a row with a nil in its key only because of this fault, so each caller needs checking before the lookup changes. A caller that means *nil matches nil* should say so with `BuildRowEqualExpression`, as application transactions do since K82. Joining `TK` to a table with the same two pairs matched both rows, the nil one included. Whether that is right was not examined, and this ticket does not ask for it to change.

Found while researching `bug-two-conditions-on-one-column-return-rows-that-meet-only-one`, which corrects the same rule for ranges.

**Gardener, 2026-12-25:** deferred past the first release. The case is narrow, and a change to a shared lookup is a larger risk just before a release than the fault is.
