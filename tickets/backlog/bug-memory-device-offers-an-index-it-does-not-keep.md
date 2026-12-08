description: A table kept in Dataphor's own memory can be declared in a legal way that makes it unusable: inserting a single row into it, or reading it in the order of one of its own uniqueness rules, stops with an internal error that names nothing.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/NativeRowTree.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: The declaration that reaches it asks for a clustered index spanning more than one column and also declares a second key over a column inside it - nothing in `libraries/`, `samples/` or the test corpus does that, so a maintainer may reasonably say the shape is not worth the seam this asks for and that a clearer error, or a refusal at `create table`, is all that is owed.
----
## What is wrong

A table on the in-memory device (`System.Temp`, or any device of class `System.MemoryDevice`) may say which of its keys or orders the rows should be physically kept in, with the tag `DAE.IsClustered` (or its deprecated alias `Storage.IsClustered`). Where that tag names something spanning more than one column, and the table also declares a key over a column that sits inside it but not at its front, the table cannot be used at all. Inserting one row fails, and so does reading the table in the order of that second key.

Measured 2026-12-08 on `modernization` at `ticket(review): bug-a-memory-table-order-index-uses-a-random-key`, through an in-process engine with no database server. Both of these declarations fail the same way:

```
create table T in System.Temp { A : Integer, B : Integer, key { A, B } tags { DAE.IsClustered = "true" }, key { B } };
insert table { row { 1 A, 2 B } } into T;
```

```
create table T in System.Temp { A : Integer, B : Integer, key { A }, key { B }, order { A, B } tags { DAE.IsClustered = "true" } };
insert table { row { 1 A, 2 B } } into T;
```

| What was run | Result |
|---|---|
| `create table` (either form) | succeeds |
| `IsSupported('System.Temp', 'select T order by { B }')` | `true` - the device says it can read the table in that order |
| `insert table { row { 1 A, 2 B } } into T` | *Exceptions occurred while attempting to validate insert transition for constraint "KeyB" defined on table "T"*, caused by *Index was outside the bounds of the array* |
| `cursor(T order by { B })` | *Runtime error: Index was outside the bounds of the array* |

The insert fails because checking the second key is itself a read of the table in that key's order, so it meets the same fault. Neither message names the table, the key, the order or anything a reader could act on.

## Why

Two pieces of code each work out, separately, which trees the in-memory device keeps for a table, and they disagree by one condition.

`NativeTable.Create` builds a tree for each key that tells any two rows apart - **unless** the clustered tree's own order already holds that key's columns (`!manager.OrderIncludesKey(ClusteredIndex.Key, nonClusteredKey)`), on the reasoning that the clustered tree can serve it. `MemoryDevice.ChooseAccessPath` offers every such key as an access path with no such condition, and the plan then says the device will read the table in that key's order.

That reasoning is sound only when the key's columns are at the *front* of the clustered tree's key, because a tree can only be read in the order of a leading part of its own key. With `key { A, B }` clustered and `key { B }` declared, `OrderIncludesKey` is satisfied - the clustered key does hold `B` - so no tree is built for `{ B }`; but `{ B }` is not a leading part of `{ A, B }`, so the clustered tree cannot serve it either. `NativeTable.IndexFor` then finds no tree, and its lookup of a missing one (`NonClusteredIndexes[IndexOf(key)]`, with `IndexOf` answering -1) is what raises the bounds error.

Without the tag the fault is out of reach, because the clustering order is then the *smallest* key the table declares, and a smaller key cannot hold another key's columns without being that key.

## The invariant behind it

**The memory device may advertise only an access path some tree of the table can actually be read in.** Nothing states or checks this today; the device re-derives the access paths from the table variable at compile time, and `NativeTable` derives the trees it builds from the same table variable when the table is created, and the two derivations are separate code. `bug-a-memory-table-order-index-uses-a-random-key` made the two agree about the *shape* of a non-unique access path, by giving both sides one method to call (`NativeTable.AccessPathOrder`); it left *which* access paths exist derived twice.

So the fix worth having is not the missing condition. It is one derivation of "the access paths a table of this table variable keeps", called by `NativeTable.Create` to build the trees and by `MemoryDevice.ChooseAccessPath` to decide what to offer, so that a tree the device names always exists. The device cannot ask the table itself, because it chooses at compile time and the `NativeTable` is made when the table is first touched - which is why the derivation has to be a shared function of the table variable rather than a question put to the table.

Two smaller things fall out of the same seam and should be settled with it, not separately:

- `NativeTable.IndexFor` answers a missing tree with an array bounds error. Whatever the caller did wrong, that is the wrong way to say so.
- `NativeTable.Create` builds a non-clustered tree for a declared order that the clustered tree already keeps in full (`key { A }` with `order { A }` gets a second tree keyed `{ A }`), because the dedup check only looks at the other non-clustered trees. Pure waste, not a defect, and the same shared derivation is where it stops.

## What this is not

Not `bug-a-memory-table-order-index-uses-a-random-key`: both halves of this cause are in that ticket's code as it stood before its fix (the `OrderIncludesKey` condition in `NativeTable.Create` is untouched by it, and the key loop it replaced offered keys with no tree-existence check either), and that ticket's own test corpus does not reach it. Not `debt-memory-device-transaction-isolation`, which is about the same files but concerns what one session sees of another's open transaction. Not `bug-sorting-by-an-unenforced-key-column-fails`, which is an engine-side sort over an order the compiler wrongly believes is already total.
