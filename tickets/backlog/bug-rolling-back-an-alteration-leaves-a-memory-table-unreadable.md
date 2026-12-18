description: If someone removes a uniqueness rule or a sort order from an in-memory table inside a transaction and then undoes the transaction, the table's definition goes back to what it was but its internal copies do not, and reading the table then fails.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: It needs a definition change and a rollback in one transaction on a table that is usually temporary, any later change to the table's keys or orders repairs it, and the fix has to give the device a part in undoing a catalog change, which it has never had.
----
## What is wrong

A table on the in-memory device keeps one tree of rows per order it can be read in. The trees are derived from the table's definition, and an `alter table` brings them back into step with it (`NativeTable.Reconcile`, called from the `AlterTableNode` arm of `MemoryDeviceSession`). Rolling that alteration back restores the definition - the catalog session undoes each key and order it attached or detached - but nothing tells the device, whose own rollback does nothing. The trees stay as the alteration left them while the definition again offers an order none of them can be read in.

Measured 2026-12-18 through an in-process engine with no database server, at `e2758402` and again with `bug-a-refused-insert-leaves-a-row-in-another-tree` in place, with the same result:

- `create table T in System.Temp { A : Byte, B : Byte, key { A }, key { B } }` holding two rows. `BeginTransaction()`, `alter table T { drop key { A } }`, `RollbackTransaction()`. After that `Count(T)`, `Count(T where A = 2)` and an insert of a new row each fail with *Table "T" keeps no access path that can be read in order { A asc include nil }.*
- `create table T in System.Temp { A : Byte, B : Byte, key { A }, order { B } }` holding two rows, with `alter table T { drop order { B } }` rolled back the same way. `Count(T)` gives 2, and a cursor over `T order by { B }` fails with the same error naming `{ B asc, A asc }`. A later `alter table T { create order { A, B } }` repaired it, because any alteration of the keys or orders derives the trees again.

Rolling back an alteration that only *added* an order is harmless: it leaves a tree that is maintained and never read.

Two more ways into the same disagreement, measured 2026-12-18 while reviewing `bug-a-refused-insert-leaves-a-row-in-another-tree`:

- **An alteration that fails after the device has done its part.** `alter table T { drop key { A }, create constraint Never A > 100 }` over `{ A, B, C, key { A }, key { B } }` is refused for the constraint, which `AlterTableNode.InternalExecute` checks after its last call to the device. After `RollbackTransaction()` the definition has `key { A }` again and a read `order by { A }` and an insert both fail.
- **An alteration the device refuses, caught and then committed.** A statement that fails inside a transaction is not undone by itself, so the catalog keeps the altered definition while the trees stay as they were - the disagreement the other way round. Over `{ A, B, C, key { A }, key { C } tags { DAE.Enforced = "false" }, order { B, A, C } tags { DAE.IsClustered = "true" } }` holding two rows with the same `C`, `alter table T { drop key { A }, create order { A } }` is refused with error 104241; catching it and letting the batch commit leaves a definition with `order { A }` and without `key { A }`, and a read `order by { A }` fails with *keeps no access path that can be read in order { A asc, C asc }.* Deriving the trees again cannot repair this one, because the rows still break the promise the definition now relies on: either the definition is undone with the statement, or the device finds out whether it can keep the new trees before the catalog is changed.

## What done looks like

After a rollback, a table on the in-memory device can be read in every order its definition offers, with the rows it held before the transaction. The two declarations above are the reproduction and belong in `Orders.d4`, beside the blocks that cover an alteration.

The rows are still in the trees in every case measured, so this is about deriving the trees again and not about recovering data. Two things a fix has to settle: the catalog's undo and the engine's undo of row changes happen in some order, and the trees have to be right for whichever runs second; and the device session that alters a table is not told when the catalog session undoes it. The `NOTE:` on `NativeTable.Reconcile` describes the gap and names this ticket.
