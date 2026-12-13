description: Dataphor has two built-in queries that list the uniqueness rules and the sort orders of a table. Asked about a query's result rather than about a stored table, each now fails with an internal error that names nothing, where it used to answer. A recent change to how the engine numbers these things is what broke it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/CatalogNodes.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Schema/Schema.cs
repro: verified
----
## What is wrong

`Keys(<table expression>)` and `Orders(<table expression>)` are two operators the engine ships (declared in `src/engine/DAE/Schema/SystemCatalog.d4`) that answer, as a table, what identifies a row of the given table and what sequences it can be read in. Both take an expression, not a name, so both can be asked about a query's result and not only about a stored table.

Asked about a query whose result has **more than one** key - or more than one order - each now fails with

```
Internal Index Error: "Duplicate key violation."
```

Measured on 2026-12-13 at HEAD of `modernization` (`936330ca`), through an in-process engine with no database server. Over `create table T in System.Temp { A : Byte, U : Byte, key { A }, key { U } }`:

| What was run | Result |
|---|---|
| `Keys(T)` | two rows, identifiers `2291` and `2292` |
| `Keys(T where A > 0)` | fails with the error above |
| `Keys(T where A > 0 over { A })` | one row, identifier `0` |

and over `create table T in System.Temp { A : Byte, B : Byte, key { A }, order { B }, order { A, B } }`:

| What was run | Result |
|---|---|
| `Orders(T)` | two rows, identifiers `2292` and `2294` |
| `Orders(T where A > 0)` | fails with the error above |

The third row of the first table is what names the cause: a derived table variable's key is numbered `0`, and `0` is the engine's "no identifier". One such key is fine; two collide.

## Why

`KeysNode` and `OrdersNode` (`src/engine/DAE/Runtime.Instructions/CatalogNodes.cs:555` and `:706`) each build a result table variable keyed on its `ID` column and then insert one row per key, or per order, of the table variable they were given. When that table variable is a *derived* one - anything but a stored table - its keys and orders are built by `TableNode.CopyKey` and `TableNode.CopyOrder` (`src/engine/DAE/Runtime.Instructions/TableNode.cs:261` and `:363`), which give each of them `Schema.Object.UnassignedID`. So every row carries the same `ID`, and the second insert is a duplicate in a result keyed on it.

This is a regression of the modernization, not a 3.1 defect. `engine-object-id-keys-and-orders` (landed; see `tickets/complete/engine-object-id-keys-and-orders.md`, commits `4373e068` and `29d5646e`) replaced a process-wide identifier counter with one owned by the engine, under the rule *a key or an order constructed where a `Plan` or a `Program` is in scope takes its identifier from that engine; everywhere else it gets none.* `CopyKey` and `CopyOrder` were put on the "none" side, with a `NOTE:` saying why: the result table variable is an artefact of the compile, never enters the catalog, and no plan is in reach in those methods. Before that, `new Schema.Key()` drew from the process-wide counter, so these copies happened to be distinct and these two operators happened to work.

Both halves of that `NOTE:` are true. What it did not account for is that a compile artefact's identifier is still *reported*, by these two operators, and that something keys on it.

## What a fix has to settle

Which of the two claims gives: that a transient key or order carries no identifier, or that the `Keys`/`Orders` result is identified by one.

- **Number them after all.** `CopyKey` and `CopyOrder` are called from `DetermineDataType(Plan plan)` chains, so a plan *is* in scope at every caller even though it is not in the method signature - the same argument that made `Schema.TableVar.CopyTableVar` take a `Plan` during that work, which the landed ticket records as a deliberate departure from its own letter. The cost is one catalog identifier per inferred key and order per compile, which is what the remarks on `NativeTable.AccessPaths` and `MemoryDevice.CanGiveRequestedOrder` already refuse to spend elsewhere, for reasons worth reading before choosing this.
- **Stop keying the result on the identifier.** `KeysNode` could key its result on `Name` - every key of one table variable has a distinct name, since `Schema.Key.UpdateKeyName` (`src/engine/DAE/Schema/TableVar.cs:1464`) builds it from the columns - and report `ID` as an ordinary column. `OrdersNode` the same. This spends nothing and changes what the result claims about itself, which a client reading the result through a cursor can notice.

Both are small. The second does not make the reported identifiers meaningful; the first does, at a price the rest of the engine has deliberately declined to pay. Whoever takes this should say which and why, in the implement ticket.

Worth checking while there: whether any other catalog operator keys its result on an identifier that a transient object can share - the same file has a dozen nodes built the same way - and whether `Schema.Object.UnassignedID` being `0` rather than something no column would ever hold makes this class easier or harder to notice.

## Reproduction

A block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/` - the `Orders` script already covers keys and orders of tables in memory and would take it, or a script of its own if the fix turns out to be about the catalog operators rather than about orders. Two statements are enough: `Keys(<a two-key expression>)` and `Orders(<a two-order expression>)`, each asserted to answer the expected number of rows. Both fail at HEAD.

## What this is not

Not `bug-sorting-by-an-unenforced-key-column-fails` (`tickets/implement/`), which this was found while measuring, and which produces the same error text from a different place - a sort buffer rather than a catalog operator's result. Nothing in either depends on the other.
