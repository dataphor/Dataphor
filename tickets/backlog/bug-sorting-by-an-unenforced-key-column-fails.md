description: A table may declare a uniqueness rule and tell Dataphor not to check it. If the data then breaks that rule, sorting the table by those columns stops with an internal error that names nothing, instead of either sorting or saying what is wrong.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/OrderTables.cs
repro: verified
severity: edge-case
likelihood: contrived
tradeoffs: An unenforced key is a promise the application makes and asks the engine not to check, so a maintainer may reasonably say that breaking it is the application's fault and that all that is owed here is a clearer error - or nothing at all, since the only way to reach it is to lie to the engine.
----
## What is wrong

A D4 table can declare a key and tag it `DAE.Enforced = "false"`: the columns are unique, the application promises, and the engine is asked not to spend anything checking it. `libraries/` uses this for the catalog's own tables and `tests/libraries/TestFramework.Coverage.Scripts/Documents/TestSargabilityWithConversion.d4` uses it in a test.

If the data in such a table does contain two rows with the same value in those columns, sorting the table by them fails with

```
Internal Index Error: "Duplicate key violation."
```

The error names no table, no column and no statement, and it comes out of a sort the application did not ask for by name. Measured 2026-12-08 on `modernization`, through an in-process engine with no database server, on the table

```
create table T in System.Temp { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } };
```

holding `(1, 10), (2, 20), (3, 20), (4, 30)`:

| What was run | Result |
|---|---|
| `cursor((T where A > 0) order by { U })` | fails with the error above |
| `cursor(T browse by { U })` | fails with the error above |
| `cursor(T order by { U })` | succeeds |

The third succeeds for a reason that is incidental: the table is on the in-memory device, which serves that one from an index it keeps, and that index is keyed on the order *completed* with the table's key. Put the same table in a SQL device, or wrap it in anything the device cannot serve - the `where` in the first row is enough - and the engine sorts, and the sort is what fails.

## Why

Two pieces of the engine disagree about whether an unenforced key makes an order unique.

`Compiler.IsOrderUnique` (`src/engine/DAE/Compiling/Compiler.cs`) answers yes if the order contains the columns of any key that is not sparse. It does not look at whether the key is *enforced*. So for the table above, `order by { U }` is taken to be a total order already, and `Compiler.EnsureOrderUnique` - which exists to append the clustering key to a partial order, so that every order the engine works with is total - appends nothing.

`SortTableBase.InternalOpen` (`src/engine/DAE/Runtime.Data/OrderTables.cs`) is what every engine-side sort, copy and browse buffer is built on. It makes a table variable with the node's columns, **no keys** and one order - the node's - and hands it to `NativeTable`. With no keys, `Compiler.FindClusteringOrder` falls back to the first order, so the buffer's clustered index is keyed on exactly that order; and a tree's entries are keyed, so the second row with `U = 20` is a duplicate and the insert throws.

The invariant being broken is the one `EnsureOrderUnique` is named for: **an order a plan node carries is a total order over that node's table variable.** Every sort buffer depends on it, and nothing checks it.

## What a fix has to decide

Whether an unenforced key may be trusted for *uniqueness of an order*. Both answers are defensible and they are not the same size.

- **Do not trust it.** `IsOrderUnique` requires `key.Enforced` as well as `!key.IsSparse`, so an order over an unenforced key's columns is completed with the clustering key like any other partial order. The sort then works and gives a stated sequence. The cost is that this changes what *every* partial order completes to on a table with an unenforced key, and the completed order is what a plan advertises and what a SQL device emits in its `order by` - so it is a visible change on tables that are keeping their promise too, and it wants the migration note that goes with it.
- **Trust it and guard the seam.** Leave the completion alone and assert at `SortTableBase.InternalOpen` that the order its buffer is about to be keyed on is unique over the buffer's table variable, so that a partial order reaching a sort is reported against the statement that caused it rather than as a duplicate-key error from inside a tree. This catches the whole class - any future reason an order arrives partial - and says nothing about what "unenforced" means. It does not make the statement work.

The second is the smaller change and the one that improves the diagnosis; the first is the one that makes the statement answer. They are not exclusive.

## What this is not

Not `bug-a-memory-table-order-index-uses-a-random-key`, which fixed the in-memory device's own index for a non-unique order and is what makes the third row of the table above succeed. This was found while writing that ticket's coverage script, and verified against a path that fix does not touch - the first row above involves no device access path at all. Not a sparse key either: `IsOrderUnique` already excludes those, which is why an order over a sparse key's columns is completed and sorts correctly.
