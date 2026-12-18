description: Dropping an in-memory table inside a transaction and then rolling the transaction back brings the table back with none of its rows, and nothing reports an error, so an application that relies on the rollback to undo the drop silently loses the table's data.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Schema/Device.cs
repro: verified
severity: corruption
likelihood: unusual
tradeoffs: The behaviour is almost certainly as old as 3.1, dropping a table and then rolling the drop back is rare outside scripts that rebuild a schema, and a fix has to keep a dropped table's rows alive until the outermost commit, which is new bookkeeping in a device whose transactions are otherwise just the engine's undo log.
----
## What is wrong

A table on the in-memory device (`System.Temp`, or any device of class `System.MemoryDevice`) loses all of its rows when a `drop table` of it is rolled back. The table variable comes back, so the table can be read and written, but it is empty, and the rollback reports success.

Measured 2026-12-18 at `983f4f3d` through `dataphor d4 run --in-process` over a copied library folder, with no database server:

```
create table P3 in System.Temp { A : Byte, B : Byte, key { A } };
insert table { row { 1 A, 1 B }, row { 2 A, 2 B } } into P3;
begin
	BeginTransaction();
	drop table P3;
	RollbackTransaction();
end;
// Count(P3) now gives 0; the rows were (1,1) and (2,2).
```

The same with an `insert` and a `delete` before the drop in that transaction (`drop table` run through `Execute`, so that the block compiles) also ends with `Count` 0 where 2 was expected, and the rollback again raises nothing - so the undo of the earlier row changes runs against a table that is no longer the one they were made in.

## Where it comes from

- The `DropTableNode` arm of `MemoryDeviceSession.InternalExecute` drops the table's storage at once (`NativeTable.Drop`, then removes it from the device's tables).
- The catalog's undo of the drop is `DropDeviceTableInstruction.Undo` in `CatalogDeviceSession`, which calls `CreateDeviceTable`, and the memory device answers that the way it answers any `create table`: with a new, empty table.
- Nothing keeps the dropped rows to give back.

This is the same family as `bug-rolling-back-an-alteration-leaves-a-memory-table-unreadable` (K66): the memory device takes no part in the catalog's undo of DDL. That ticket added `Schema.DeviceSession.AfterCatalogRollback`, called once the catalog's rollback has run, and the memory device uses it to bring altered tables back into step; a fix here may use the same point, or keep the dropped storage aside until the outermost commit and hand it back from the catalog's undo instead of creating an empty table.

## Expected

A rolled-back `drop table` leaves a memory table holding exactly the rows it held before the transaction began, as it does for a rolled-back `delete` of every row. The reproduction belongs in a coverage script beside the K66 blocks at the end of `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, or in a script of its own.
