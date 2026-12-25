description: Looking a row up by key is one call that every kind of table answers, and the engine sometimes hands it fewer columns than the table sorts by. Some tables treat that as "match on what I was given" and others as "match on these columns and nothing in the rest", which answers "no such row" for a row that is certainly there - so a join on a key that exempts empty values from the rule it declares may quietly drop rows.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/TableValue.cs, src/engine/DAE/Runtime.Data/RowTreeScan.cs, src/engine/DAE/Runtime.Data/JoinTables.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: The fix settles a contract that every table implementation in the engine shares, so it needs care out of proportion to its size, and an application that met the wrong answer will have written its query another way.
----
## The unsettled contract

`ITable.FindKey(row)` positions a cursor on the row that carries the given key values. Its summary in `src/engine/DAE/Runtime.Data/TableValue.cs` says "the row must be a superset of the current order key of the table", and `FindNearest` beside it is the call documented to accept a *partial* key - fewer columns than the table's order, matching on the ones given. The implementations do not agree on what the narrow case means:

- `RowTreeScan.EnsureKeyRow` (`src/engine/DAE/Runtime.Data/RowTreeScan.cs:644`) accepts a row whose columns are a leading subset of the tree's key and searches on exactly those; `NativeRowTree.Compare` stops at the shorter of the two rows. So a table kept in memory answers "match on what I was given".
- The base `Table.EnsureKeyRow` (`src/engine/DAE/Runtime.Data/TableValue.cs:871`) *widens* a narrow row to the full order and leaves the added columns with no value. `BrowseTable.InternalFindKey` and `ScanTable.InternalFindKey` both go through it, and the comparison that follows treats a column with no value as sorting before every value, so the lookup answers "not found". A table read through a device's own ordered read answers "no such row".

Nobody wrote down which is right, so both readings are load-bearing somewhere and each is a wrong answer where the other is assumed.

## Where it bites

A join, a semijoin and a `without` all make the narrow call. `ConditionedTable.InternalOpen` (`src/engine/DAE/Runtime.Data/JoinTables.cs:34`) builds its two search rows from the **join keys** - `new Schema.RowType(Node.RightKey.Columns)` - and the searched algorithms hand one of them to `FindKey` on whichever side was made searchable (`JoinTables.cs:203` and a dozen like it). The side that was made searchable claims the join key's order *or an extension of it*: `Compiler.EnsureSearchableNode` leaves a source alone when the order it needs is already a leading part of what that source claims, and an order it has to emit is completed with the table's clustering key where the join key does not tell two rows apart on its own (`Compiler.EnsureOrderUnique`). A **sparse** key is exactly such a key: it exempts rows leaving one of its columns empty from the rule it declares, so an order over its columns is completed and a join on it gives `FindKey` one column against a claim of two - which the in-memory device answers correctly and a browse over a device's ordered read, by the reading above, does not. A key tagged `DAE.Enforced = "false"` was the other such key until `decide-what-an-unchecked-uniqueness-rule-promises` settled that the server relies on the promise such a key makes (`docs/reference/tags.md`, `Enforced`), so the compiler now completes nothing for one and a browse over a SQL device's ordered read by its columns claims the join key itself. The in-memory device still claims the completed order for such a key, `NativeTable.AccessPaths` declining to depend on the promise, so that side still makes the narrow call - and is the side that answers it correctly. The widening reading is therefore reached through a sparse key now, with the unenforced key left as the shape that shows the two readings disagreeing rather than as the one that bites.

Read from the code, not measured: nothing here has been run. What would confirm it is a join whose right side is a table in a SQL device with a sparse key, joined on that key, with the right side served by a `BrowseTable` - which is what `EnsureSearchableNode` produces where the emitted order is device-supported but not searchable. `TestFramework.SQLRecorder`'s recording connection answers runtime questions about the shared SQL device with no database server, and `DATAPHOR_TEST_MSSQL` turns on the live passes; either route can show whether such a join drops the rows it should match. A join on a *policed* key is unaffected, because the claim is then the key and the row is not narrow at all.

## Measured since: `having` and `without` give a wrong answer with no sparse key

Measured 2026-12-25 against SQL Server 2016 LocalDB and PostgreSQL 16.2, with the same result on both. Every key is an `Integer`-led policed one, so neither a sparse key nor a difference in sorting is involved:

```d4
create table OI in System.Temp { K : Integer, W : Integer, key { K } };         // 1, 2, 3
create table EIS in Dev { K : Integer, S : String, V : Integer, key { K, S } };         // (1,a) (1,b) (2,a)
```

| Row count of | `EIS` on the device | a copy of it in memory |
|---|---|---|
| `OI having EIS` | **0** | 2 |
| `OI without EIS` | **3** | 1 |

The right side is joined on the leading part of its key, so the search row has one column against a claimed order of two, and the lookup finds nothing for any row. A `having` or `without` whose right side is a detail table held in a database server and keyed by master and line is an ordinary thing to write. The section above expected the narrow call to need a sparse key, which is why this ticket used to say it was contrived.

## Why this is one ticket and not two defects

The engine already has an instance of the same disagreement resolved the other way round: `RestrictNode.DetermineRestrictionAlgorithm` built a seek's search value from the claimed order rather than from the key, and `debt-a-seek-needs-a-condition-per-claimed-column` fixes it by not seeking at all where the claim is longer - deliberately *not* by narrowing the search row, because of the base `EnsureKeyRow` above. The join site assumes the opposite. Both sites exist because one call means two things, so the thing to settle is the call, and the two sites then follow from whichever answer is chosen:

- **"A partial key is legal"** - the base `Table.EnsureKeyRow` stops widening and the comparisons stop at the shorter row, the way the tree already does. Then the join is right as written and a seek by a partial key becomes available again.
- **"A partial key is not legal"** - `FindKey` says so where it is given one, loudly, instead of answering "not found"; the join builds its search row over the claim and fills the rest, or positions with `FindNearest` and verifies, the way `ScanTable` does.

The first is the smaller change and matches what the documentation of `FindNearest` implies about `FindKey`; the second is safer against a caller that was relying on a full-width match. Whoever takes this should pick one, say which, and then correct both sites rather than fixing a reported symptom at one of them.

## A second fault behind this one: `having` and `without` look at one row of several

By reading, 2026-12-25, not run. `SearchedHavingTable` and `SearchedWithoutTable` ask `FindKey` once per outer row and look at the first row the device returns. On a case-insensitive SQL Server several rows of the right side can share the value under the database's rules, and that first row can be `a` when the outer row holds `A`, so the row is reported missing although `A` is there. Nothing shows it today, because the narrow call above finds nothing at all. Correcting this ticket exposes it.

`bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case` corrects the same fault in the joins, by asking the device for every row it calls equal to the key and letting the engine compare those. The same table serves here where `Order.IsDeviceSequence` is true over the join's columns and the right key is not unique. Test both operators over a text key on SQL Server, not only over an `Integer`.
