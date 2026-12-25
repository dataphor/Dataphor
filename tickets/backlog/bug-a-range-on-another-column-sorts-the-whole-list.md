description: A list that Dataphor has to filter itself becomes very slow when it also has a condition such as "amount greater than 0" on a column it is not sorted by. The whole table is read and sorted again each time the user jumps to another place in the list, not only when it opens.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs
repro: verified
severity: edge-case
likelihood: normal-use
tradeoffs: The rows are right and only the time is wrong, and the sort does pay off where the range is small and the sorted copy is searched many times, so a fix has to tell the two situations apart.
----
# A range on another column sorts the whole list

## What happens

`BigList` is a table on a SQL device, keyed on the text column `K`. `BigUnmapped` is a D4 operator the device does not translate, so the engine evaluates that condition, and everything above it. The list is ordered by `K`.

Measured 2026-12-25 on SQL Server 2016 LocalDB, Debug, 50,000 rows, one run each. The engine was the one that `a-list-over-a-view-reads-its-whole-source-on-opening` leaves. The engine before it gave the same times for the first row.

| List | Open and read one row | Go to the last row and back one |
|---|---|---|
| `(BigList where BigUnmapped(V)) where V > 0` | 2,683 ms | 2,659 ms |
| `(BigList where BigUnmapped(V)) where V + 0 > 0` | 20 ms | 5 ms |

The two conditions mean the same. At 200,000 rows, the first form over a view took 11 s to open and 11 s for the move.

The list also shows D4's order (capital letters first) where the second form shows the database's.

## Cause

`V > 0` compares a column with a value, so `RestrictNode` can answer it with a scan of a range (`ScanTable`), which needs its source sorted by `V`. `RestrictNode.DetermineRestrictionAlgorithm` calls `Compiler.EnsureSearchableNode`, which puts a sort by `V` over the engine's rows. `ShowPlan` shows it: `order { V, K }` between the two restrictions. `V + 0 > 0` is not such a comparison, so the engine tests each row as it arrives (`FilterTable`) and the device's order survives.

The sort costs a read of the whole source, which is what the scan was meant to save. It also loses the order the list needs. Each statement of the list (`BrowseNode`) then sorts by `K` again above it, and a list runs a new statement each time it is repositioned.

## Expected behaviour

- A range over a source that is not already in the range's order tests each row, and does not sort the source first, where one pass is all that is asked of it.
- A list with such a condition opens and moves as fast as the same list without it.
- A source that can be searched by the column already, through an index of a memory table or a device's order, goes on being scanned.

## Worth knowing

- `DeviceBrowseProbe.SameRows` lists expressions that have to show the same sequence as the same rows written in place. `(...) where V > 0` fails that check today and would pass.
- `DeviceSequenceProbe` checks that `SequenceInteger where I >= ...` is answered by a `ScanTable`. That one is over a device's order and should stay.
- An equality on every column of a key takes the other branch (`SeekTable`) and adds a sort in the same way. It was not measured.
- Whether release 3.1 did the same was not checked.
