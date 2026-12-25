description: Listing a table in the order of its key fails with an internal error when the key column's type has been given its own sort order, so a form over such a table cannot open.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/NativeRowTree.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/CursorTest.cs
repro: verified
severity: wrong-result
likelihood: unusual
----
# An order that names a column twice fails

A type can be given a default sort (`create sort`) that calls two different values equal, such as one that ignores case. The engine also keeps a *unique* sort for the type, which tells any two values apart. Ordering by such a column is completed with the unique sort where the order has to tell every row apart. When that column is itself the key, the order names it twice: `{ K by the default sort, K by the unique sort }`. Several places in the engine cannot handle such an order.

## Reproduction

Measured 2026-12-25 with `dataphor d4 run --in-process`, no database server. Each expression was read through a cursor with capabilities `{ navigable, backwardsnavigable, searchable }`.

```d4
create type Nm like String;
create sort Nm using CompareText(left.value, right.value);
create table U in System.Temp { K : Nm, W : Integer, key { K } };       // apple, APPLE, Banana
create table X in System.Temp { ID : Integer, K : Nm, key { ID } };     // the same three names
```

| Expression | Result |
|---|---|
| `U browse by { K }` | *A nil was encountered where a value was expected*, caused by *Object reference not set to an instance of an object* |
| `U where W > 0 browse by { K }`, `U browse by { K, W }` | the same |
| `U times V`, no order asked for (`V` is any other table) | the same, with or without two names that differ only in case |
| `U order by { K }` | *Two rows have the same values for order { K asc, K asc }, and nothing else tells them apart* |
| `X browse by { K }`, `U browse by { W }` | right, 3 rows each way |

Without the `create sort`, `U times V` reads correctly. A type whose sort is total but different, such as an `Integer` in reverse, gets the same doubled order, because the engine compares the text of the two sorts to decide whether they are the same.

## Causes

- **The null reference.** `BrowseNode.EmitOriginNode` in `OrderNodes.cs` copies the order's columns without their sorts. The second `K` then looks like a duplicate of the first, `OrderColumns.Add` refuses it, and building the text of that error reads the sort that was left out. Taken from the stack trace. The row type built from the same order also has two columns of one name.
- **The false tie.** `apple` and `APPLE` differ by the second `K`, so the order does tell them apart. Not traced. The likely reason is that the row holding the sort key is filled by column name, so the second `K` is never given its value and is nil in every row. Confirm this first.
- **A key's order built from the wrong sort.** `Compiler.EmitBrowseNode(Plan, TableNode, Schema.Key, ...)` gives a key's columns the default sort, where `OrderFromKey` and the matching `EmitCopyNode` and `EmitOrderNode` give them the unique one. That is where `U times V` gets its doubled order from. With the unique sort there, tried on an engine built outside the tree, `U times V` answers where no two names tie and still fails with the false tie where two do. `SQLDevice.DetermineCursorBehavior` also adds a key's columns with the default sort.

K71 in `docs/modernization-plan/known-defects.md` is the same doubled order reaching the SQL text a device generates, which is already fixed.

## What is wanted

Every expression in the table returns its three rows, forwards and backwards. Ordering by `K` follows the type's own sort, with names that differ only in case next to each other in a fixed sequence. A search finds the row asked for, not one that merely ties with it.

`bug-a-cursor-over-an-outer-join-leaves-out-the-rows-with-no-match` also changes `OrderNodes.cs` and how an order is completed, so the two should not be worked at the same time.
