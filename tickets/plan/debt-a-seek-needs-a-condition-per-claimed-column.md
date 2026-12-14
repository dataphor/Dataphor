description: When the engine looks up a single row by a table's key, it builds the search value from the order the rows are known to arrive in rather than from the key it was asked to look up. Where those are not the same thing the lookup stops with an internal error naming nothing, which a table held in memory with an unchecked uniqueness rule runs into on any lookup by that rule's columns.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Runtime.Data/RestrictTables.cs, src/engine/DAE/Runtime.Data/RowTreeScan.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: The one D4 shape that reaches this is a table in the in-memory device with an unenforced key, which is an unusual declaration, so the fix buys little behaviour a user can see - and the engine's own planner is a place where a wrong change is expensive.
----
## What the code assumes

A restriction whose condition is an equality test against every column of some key of the table is answered by a **seek**: one lookup, at most one row (`RestrictNode.DetermineRestrictionAlgorithm` sets `_restrictionAlgorithm` to `SeekTable`). Before it does that, it asks the engine to make the source searchable by the key's order (`Compiler.EnsureSearchableNode`), which inserts a sort or an ordered read only when the source does not *already* arrive in that order - the key's columns being a leading part of what the source claims is enough.

Then it builds the list of condition expressions the seek's search value is made of:

```csharp
Order = CopyOrder(SourceNode.Order);
_firstKeyNodes = new Condition[Order.Columns.Count];
for (int index = 0; index < _firstKeyNodes.Length; index++)
	_firstKeyNodes[index] = new Condition(_conditions[Order.Columns[index].Column][0].Argument, false);
```

One condition per column of **the order the source claims**, where the conditions it has are one per column of **the key it was asked to seek by**. Those two are the same list only when the source's claimed order is exactly the key. Where the source claims more - the key's columns followed by others, which `EnsureSearchableNode` accepts without re-ordering anything - the loop asks `_conditions` for a column no condition mentions, and indexing that empty list throws `IndexOutOfRangeException`, which reaches the caller of the statement as *Index was outside the bounds of the array* and names nothing: not the table, not the column, not the statement.

`SeekTable.InternalOpen` makes the same assumption from the other side. It builds its search row over the whole of `_sourceTable.Order.Columns` and fills only the first `FirstKeyNodes.Length` of them, so a row with the extra columns left nil would be searched for literally - and a search for `(2, nil)` in a table holding `(2, 20)` finds nothing. The trees themselves do not need that: `NativeRowTree.Compare` and `Scan.EnsureKeyRow` both accept a search row that is a leading subset of the tree's key, which is how a seek by a partial key is meant to work.

## Why nothing hits it

Every plan node that a restriction can sit on claims an order that is exactly a key: a base table variable claims `Compiler.OrderFromKey(Compiler.FindClusteringKey(...))` in the memory device, the catalog device and both SQL devices, and `ProjectNode`, `ExplodeNode` and the table-selector nodes do the same. The one node that claims something longer is the memory device's *ordered* scan, which claims the whole of the access path it read - and D4 has no syntax that puts a restriction above an order: `order by` is a clause of the whole `select`, so `(select T order by { A, B }) where A = 1` is a syntax error and there is no view or sub-expression form that nests them the other way round. So the shape is unreachable from D4 today.

It was reachable from C#, measured 2026-12-13: with an intermediate version of `bug-memory-device-offers-an-index-it-does-not-keep` in which the memory device's plain scan claimed the clustered tree's own key rather than the table's clustering key, `create table U in System.Temp { A : Integer, B : Integer, key { A }, order { A, B } tags { DAE.IsClustered = "true" } }` failed on the key check compiled with it, with `IndexOutOfRangeException` thrown from `ColumnConditions.get_Item` inside `RestrictNode.DetermineRestrictionAlgorithm`. That ticket shipped without the shape - its device claims a key order, and its ordered scan takes the shortest access path that gives the order asked for, so neither offers the planner an order longer than the key it is seeking by. Both of those are reasonable in themselves, but each is now also load-bearing for this assumption, which is recorded in a `NOTE:` at the first of them (`MemoryDevice.InternalExecute`) and in [the memory device's architecture page](../../docs/architecture/devices/the-memory-device.md).

## What a fix would mean

The seek should be built from the key it was asked to seek by, not from what the source happens to claim:

- `_firstKeyNodes` sized and filled from the seek order, which is where the conditions come from.
- `SeekTable`'s search row built over the seek order's columns, so a seek by a leading part of a longer order is a partial-key lookup - which the trees already answer correctly - rather than a search for a row with nils in the columns beyond the key.
- `Order` can go on being the source's own claim: the result of a seek is at most one row, so the order it claims is only what a consumer above it may rely on.

Done means the shape above cannot throw. Whoever takes this should expect the cheapest honest test to be a C# one over `RestrictNode` rather than a D4 script, because no D4 reaches the shape - and should say so rather than inventing a D4 reproduction. One alternative worth weighing first: make `EnsureSearchableNode` insist that the claimed order be the seek order exactly, so the shape never arrives. That is a smaller change and a worse one - it would make the engine re-order results it can already seek in, and the memory device's shortest-path rule exists so that the claim is tight rather than so that the planner is protected.

## An arm reached from plain D4, measured 2026-12-14

**The claim above that "the shape is unreachable from D4 today" is wrong**, and the counter-example needs no `DAE.IsClustered` tag, no duplicate data and no C#: a table on the in-memory device with an **unenforced** key cannot be restricted by that key's columns at all.

```
create table PR in System.Temp { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } };
insert table { row { 1 A, 10 U } } into PR;
insert table { row { 2 A, 20 U } } into PR;
Count(PR where U = 10)   -- Index was outside the bounds of the array
```

Measured at `06463dc4` through an in-process engine with no database server (`dataphor d4 run --in-process` over a copied library folder), and again at `de953a12` with only that commit's engine built, so it is not the doing of `bug-sorting-by-an-unenforced-key-column-fails`. It fails with the promise **kept** - the two `U` values above are distinct - and on an empty table, because it is a compile-time failure, not a data-dependent one.

The composition is exactly the one this ticket describes. `U` is a key, so the restriction is seekable; the source claims the clustering key's order `{ A }`, which does not lead with `U`, so `Compiler.EnsureSearchableNode` inserts an ordered read by `{ U }`; `Compiler.IsOrderUnique` does not count an unenforced key as making an order unique, so `EnsureOrderUnique` completes that order to `{ U, A }`; and the source then claims two columns where one condition exists. `Count(PR where A = 1)` succeeds beside it, because `{ A }` is the clustering key and needs no re-ordering.

Two things follow. The failure is **not** reachable on a catalog table (`Count(TableVars where Name = 'System.TableVars')` answers 1, measured the same day) even though every catalog key is unenforced, because the catalog device answers the restriction itself and the engine never plans the seek - so the device-supported path hides this everywhere except the in-memory device and the buffers a sort or a union materializes into. And fixing this ticket leaves a second question behind rather than closing the shape: a seek by an unenforced key returns at most one row, which is right or wrong according to what `DAE.Enforced = "false"` promises, and that is `decide-what-an-unchecked-uniqueness-rule-promises` in `tickets/blocked/`, not this ticket. Fix the lookup here regardless - it is wrong under either answer.

This also means the cheapest honest test is no longer only a C# one over `RestrictNode`: the shape above is a D4 reproduction, and `Orders.d4` is where it belongs, beside the two unenforced-key tables already there.

Appended from the fix stage of `bug-a-clustering-key-may-be-one-two-rows-can-share`, which met it while measuring a candidate for that ticket.
