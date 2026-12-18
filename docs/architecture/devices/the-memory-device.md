# The memory device

How a table on the in-memory device is stored, which orders it can be read in, and the one rule that keeps the orders a plan claims and the trees that serve them the same thing. Part of the [Dataphor architecture](../../architecture.md); what every device does with the plan nodes it claims is on the parent page, [devices.md](../devices.md).

`System.MemoryDevice` keeps each table as a set of **trees** - B+ trees of rows, one clustered and any number of non-clustered (`NativeTable`, `NativeRowTree`). The clustered tree holds the rows themselves, keyed on one order with every other column as its data. A non-clustered tree is keyed on another order and carries the clustered key as its data, so reading a row through it costs a second lookup. `System.Temp` is a memory device, and so is every table a sort, a union or an explode materializes into, and the private buffer behind the catalog's virtual tables (`LocalTable`).

**Which order a table is kept in can be chosen.** A key or a declared `order` may carry the tag `DAE.IsClustered` (`Storage.IsClustered` is a deprecated alias), and `Compiler.FindClusteringOrder` then answers that one rather than the smallest key's. `Compiler.FindClusteringKey` answers the *key* that choice names - the tagged key where it is not sparse, and otherwise the smallest non-sparse one - which is not the same question: a tagged declared order need not be unique and need not even begin with a key, and a tagged sparse key is not unique either, since a sparse key permits any number of rows with a nil in one of its columns. Where the two answers differ the tag still gives the physical ordering, because the clustered tree is keyed on the clustering order completed with the clustering key.

## One derivation, and the leading-part rule

The orders a table offers are derived in one place, `NativeTable.AccessPaths`, and everything that has to agree on the answer reads that list: the trees are built from it, the device offers exactly those orders as the access paths of an ordered scan, and the buffers read a table in the first of them. The list is the clustered tree's key first, then one order for each key and each declared order of the table variable.

The trees themselves are built when the table is first touched, from the list as it then stands, so an `alter table` that adds or drops a key or an order would leave them a derivation behind. The alteration therefore derives the list again and brings the table back into step with it, keeping its rows (`NativeTable.Reconcile`): a tree is built and filled from the rows the table already holds for an order it has gained, one whose order is no longer derived is dropped, and where the clustering order itself moved - the `DAE.IsClustered` tag put on a different key or order - every tree is rebuilt, because the clustered tree's key and the row type of its data both change with it. An alteration that leaves the derived orders as they were does nothing to the trees (K59).

What the clustered tree is keyed on is the **clustering order completed with the clustering key**, which is how the engine completes any partial order (`Compiler.EnsureOrderUnique`). The completion matters because the clustered tree holds the rows: its key has to tell any two of them apart, and a tagged declared order need not. Where the order cannot be completed - it sorts a clustering key column under a comparison other than the default, so appending that column would name it twice and leaving it out would leave the key non-unique - the tag's physical ordering is given up: the clustered tree is keyed on the clustering key, the declared order is not an access path at all, and the engine sorts for it as it does for any order no tree keeps.

Then the rule that ties the list to the trees:

> **A tree can be read in an order only where that order is a leading part of the tree's own key.**

Appending to a key cannot change where the first columns put a row, so a tree keyed `{ A, B }` gives `{ A }` for free - but it says nothing about where the rows sit in `B` alone. That is the test `Schema.Order.Equivalent` makes and the lookup `NativeTable.IndexFor` performs, and it is what decides which of the access paths needs a tree of its own: one that an earlier path's tree can be read in is still offered, and still served, by that tree.

So "what orders does this table offer" and "what trees does it keep" are **one derivation and two rules**, not one of each. Conflating them is a defect in either direction. A device that offered only the orders that have trees would hide a key whose columns an earlier tree already covers, and the engine would then have to sort for a key it could seek by; while a device that kept a tree for every order it offers builds duplicates. The older fault was worse than either: the condition that decided whether a key needed a tree asked whether its columns appeared *anywhere* in the clustering order rather than at its front, so a declared key sitting inside a multi-column clustering order got no tree while the device went on offering it. A table that offers an order no tree can be read in cannot take a single row, because checking a second key on an insert is itself a read of the table in that key's order (K58).

## What a plan claims, and what the scan gives

A plan node carries the order its result comes back in, and a consumer is entitled to act on it: `Compiler.EnsureSearchableNode` inserts a sort or an ordered scan only where the order a seek needs is *not* already a leading part of what the source claims. So a claim that is false is a wrong answer and not a missed optimization - a seek performed directly on a scan that is really in some other order compares the wrong column and finds nothing, with no error (K58 again).

Two rules keep the claim honest, one on each side of the device:

- **A plain scan opens the tree that can be read in the order the plan claimed**, rather than the clustered tree whatever the claim was. The claim is the clustering key's order, and `AccessPaths` always offers that order, so `IndexFor` always finds a tree for it. For a table whose clustering order is a declared order those are two different trees, and reading the row through the non-clustered one costs the second lookup - the price of the tag on such a table.
- **An ordered scan claims the whole of the access path it took**, and the shortest path that can give the order asked for is the one it takes. The rest of the path is the tie-break between rows the named columns cannot separate, which is part of the answer and has to be stated; taking the shortest keeps the claim from carrying columns the expression never named, which a consumer may have no condition for.

The claim a plain scan makes stays a *key* order for that second reason. D4 leaves the tie-break of a partial order unspecified, so a device's need not be the engine's own - `Compiler.EnsureOrderUnique` completes with the clustering key ascending, where a backwards scan of the same tree gives it descending - but it does have to be stated and stable.

## Reading and writing a table

`NativeTable` serializes access to its trees with a reader-writer lock, held for one call and never between calls, so a cursor left open never blocks a writer. Insert, update, delete, truncate and drop hold it for writing; `HasRow` and every call on a scan hold it for reading. A scan keeps its position valid through the trees' row-moved and row-deleted events, which run on the writer's thread inside the write lock. Every table has one, including the private buffers, whose lock is never contended.

An update refused for a duplicate key changes nothing in any of the table's trees: every tree is asked whether it holds the new key before any is written, because which tree refuses depends on the declaration (K63). That covers a duplicate key only; a write that fails part-way for another reason, such as a sort operator that raises, can still leave the trees disagreeing.

That lock serializes statements and not transactions. The device keeps no transaction log of its own - the code for one is behind `USEMEMORYDEVICETRANSACTIONS` and is not compiled - so a transaction on a memory table is not isolated from another session's: what one session writes inside one, another sees at once.
