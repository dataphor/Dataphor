description: Dropping an in-memory table inside a transaction and then rolling the transaction back brings the table back with none of its rows, and on the file-backed simple device it also deletes the table's data file; nothing reports an error, so an application that relies on the rollback to undo the drop silently loses the table's data.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Server/ServerProcess.cs, libraries/SimpleDevice/Source/SimpleDevice.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, libraries/Frontend/Source/Device/FrontendDevice.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/devices/the-memory-device/altering-a-table.md, docs/modernization-plan/known-defects.md
difficulty: hard
repro: verified
----
## What is wrong

A `drop table` of a table on the in-memory device (`System.Temp`, or any device of class `System.MemoryDevice`) that is then rolled back gives the table back empty, and the rollback reports success. On a `SimpleDevice` (class `SimpleDevice.SimpleDevice`, the memory device that saves each table to a file under the instance's `Data` folder) the same rollback also **deletes the table's data file**, so the rows are lost on disk as well.

Measured 2026-12-18 at `6315c19f` through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied `Libraries` folder and a temporary instance directory (`DATAPHOR_INSTANCE_DIRECTORY` set to it), no database server:

```
// setup, one run
begin
	create table P3 in System.Temp { A : Byte, B : Byte, key { A } };
	insert table { row { 1 A, 1 B }, row { 2 A, 2 B } } into P3;
end;
begin
	BeginTransaction();
	Execute('drop table P3');
	RollbackTransaction();
	raise Error('count after rollback: ' + Count(P3).ToString());
end;
```

prints `count after rollback: 0` (expected 2). The same with `insert row { 3 A, 3 B } into P4; delete P4 where A = 1;` before the drop in the same transaction also prints 0 (expected 2: rows 1 and 2) and raises nothing.

SimpleDevice, two separate runs against the same instance: run 1 `RegisterLibrary('SimpleDevice'); create device SimpleRb reconciliation { mode = { command }, master = device } class "SimpleDevice.SimpleDevice"; create table S1 in SimpleRb { A : Byte, B : Byte, key { A } }; insert ... (1,1), (2,2) into S1;` leaves `<instance>/Data/SimpleDevice.S1.dat` (36 bytes). Run 2, the drop-and-rollback block above over `S1`, prints `count after rollback: 0`, and `SimpleDevice.S1.dat` is gone from disk afterwards.

## Cause

Three things together.

- **The drop is immediate.** The `DropTableNode` arm of `MemoryDeviceSession.InternalExecute` (`MemoryDevice.cs`, near the end of that method) calls `NativeTable.Drop`, which frees every tree's rows, and removes the table from its `NativeTables` collection.
- **The undo of the drop is a fresh create.** `CatalogDeviceSession.DropTable` logs a `DropDeviceTableInstruction`; its `Undo` calls `CreateDeviceTable`, which executes a `CreateTableNode` on the table's device. The memory device answers that like any `create table`: `EnsureNativeTable` builds a new, empty `NativeTable`. `SimpleDeviceSession.InternalExecute` additionally answers a `CreateTableNode` by adding a new header and, under reconcile mode `command`, **deleting the table's file** (`SimpleDevice.cs`, the `CreateTableNode` branch).
- **The row undo log for the table is discarded at the drop.** `Schema.DeviceSession.Execute` (`Device.cs`, ~line 1927) calls `RemoveTransactionReferences(dropTableNode.Table)` for every `DropTableNode`, before the device sees it, so the inserts, updates and deletes the transaction made to the table before the drop are forgotten. That is why the second shape raises nothing: there is nothing left to undo against the missing table. Keeping the storage alone would therefore give back the rows as they were at the drop, not as they were before the transaction.

Order of a rollback (`ServerProcess.InternalRollbackTransaction`): every non-catalog device session is rolled back first (the memory device's row undo log is replayed there, `Schema.DeviceSession.InternalRollbackTransaction(DeviceTransaction)`), then the catalog device session (which runs the DDL undo, including `DropDeviceTableInstruction.Undo`), then `AfterCatalogRollback` on each rolled-back device session (added by K66). `ServerProcess.CurrentTransaction.InRollback` is true throughout, so a `CreateTableNode` or `DropTableNode` that a device receives while it is true is always the catalog's undo, never a user statement.

Same family as K66 (`bug-rolling-back-an-alteration-leaves-a-memory-table-unreadable`): the memory device takes no part in the catalog's undo of DDL.

## Proposed fix

Keep a dropped memory table's storage, and its row undo log, until the drop can no longer be rolled back; give the same storage back when the catalog's undo re-creates the table.

**Memory device (`MemoryDeviceSession`).**

- In the `DropTableNode` arm: when the session is in a transaction and `ServerProcess.CurrentTransaction.InRollback` is false, do not call `NativeTable.Drop` and do not remove the table from its collection. Record it as a pending drop in a per-session list (the `Schema.TableVar` by reference, the `NativeTables` collection it is in, which depends on `Storage.Scope`, and the `NativeTable`). Leaving it in the collection is what lets the row undo, which runs before the catalog's undo, find the table: `NativeTables.IndexOf` matches by reference, and the catalog no longer resolves the dropped table variable, so nothing else reaches it. A new `create table` of the same name in the same transaction is a new table variable object and gets its own storage. Outside a transaction, or during a rollback (the undo of a `create table`), drop immediately as now.
- In the `CreateTableVarBaseNode` arm: `EnsureNativeTable` already returns the existing storage when the table variable is still in the collection, so the restore is mostly free. Remove the pending-drop record for that table variable there.
- Release (really `NativeTable.Drop` and remove from the collection) the pending drops that remain when they can no longer be rolled back. Recommended: the same points `_alteredTableVars` is cleared - at the next outermost `InternalBeginTransaction`, at the end of `AfterCatalogRollback` when the session is no longer in a transaction (a pending drop whose catalog undo failed), and in `Dispose`. Not at the outermost commit itself, for the reason the comment on `InternalBeginTransaction` gives: `SimpleDevice` saves its tables after the memory device's commit and can still fail, and the rollback that follows needs the storage. Leave a `NOTE:` that the storage of a committed drop is held until the session's next transaction begins or the session closes.
- K66 interaction: a table altered and then dropped in the same rolled-back transaction comes back with its altered trees; `AfterCatalogRollback` reconciles it, because it is in `_alteredTableVars` and back in its collection. Order the release of pending drops after the reconciliation loop.

**Row undo log (`Schema.DeviceSession.Execute`).** The unconditional `RemoveTransactionReferences` for a `DropTableNode` must not run when the memory device defers the drop, or the second shape gives back the rows as they were at the drop. Suggested shape: move that call into a protected virtual hook (default: remove the references, as now) that `MemoryDeviceSession` overrides to skip when it is about to defer. Check the subclasses that derive from `MemoryDeviceSession` and keep their behaviour where they do not take the memory drop path:

- `ApplicationTransactionDeviceSession` answers `DropTableNode` itself with `return null` (its storage is owned by the application transaction) and never reaches the memory arm, so it must keep today's removal.
- `CatalogDeviceSession` derives from `MemoryDeviceSession`; the system catalog tables are not dropped in ordinary use, but confirm the hook does not change what it does.
- `FrontendDeviceSession` answers a `CreateTableNode` for `Frontend.Designers` / `Frontend.DocumentTypes` by clearing the device's designer/document-type lists under reconcile mode `command`; on a restore (create while `InRollback`) that clearing should probably not happen either - check, and guard it the same way as SimpleDevice below if it does.

**SimpleDevice (`SimpleDeviceSession`).**

- A `CreateTableNode` received while `ServerProcess.CurrentTransaction.InRollback` is a restore: do not delete the table's file. Give back the header the drop removed rather than a new one with time stamp 0 - keep the dropped `SimpleDeviceHeader` aside at the drop (released at the same points as the memory pending drops) - so that its time stamps and the device's loaded-table set still describe the file and the storage. Note the case measured above: in a fresh server process the table was never loaded before the drop, so the memory device has no storage to keep and the file is the only copy; not deleting it is the whole fix for that run.
- `InternalCommitTransaction`'s auto-save loop calls `Device.SaveTable` for every table variable in the transaction's operations, and `SaveTable` reads `_headers[tableVar]`. With the undo log kept, a committed drop leaves operations for a table with no header: skip table variables the device no longer holds a header for.
- Today a committed `drop table` on SimpleDevice leaves the file on disk (the drop branch only removes the header). Unchanged by this ticket; do not widen the scope.

## Tests

A new coverage script, recommended name `Transaction.RolledBackDrop.d4` (entry `pass`, sorted into the manifest by ordinal name, with `register: ["SimpleDevice"]` for the SimpleDevice blocks), or blocks after the K66 ones at the end of `Orders.d4` for the memory-device half. Each block is one `begin ... end` with `BeginTransaction()` / `RollbackTransaction()` and checks with `CheckCount` from `TestFramework.Coverage.Base`, as the K66 blocks do:

- drop rolled back: `Count` 2, a row found by key, and an insert accepted afterwards;
- insert and delete before the drop in the same transaction, rolled back: exactly the original rows;
- drop then `create table` of the same name in the same transaction, rolled back: the original rows, not the new table's;
- drop inside a nested transaction that commits, outer rolled back: rows back; nested transaction rolled back, outer committed: rows back;
- `alter table ... { drop order { B } }` then drop, rolled back: rows back and `TestSearchable(... order by { B }, ... browse by { B })` passes (K66 interaction);
- drop committed: a later `create table` of the same name is empty (the storage is not given back to a new table);
- SimpleDevice: drop rolled back keeps the rows and the data file. The coverage harness's server is one process, so the "never loaded" shape measured above needs the table to be created and filled, then read in a fresh session or simply not read before the drop; if the script cannot reach that shape, say so in the handoff and record the by-hand run instead.

Run by the targeted filter only (`--filter Name=<script>` plus `Name=Orders` and `Name=ApplicationTransactions`, which cover the memory device's DDL and the application-transaction session), per the project's testing rule.

## Documentation

- `docs/modernization-plan/known-defects.md`: a K67 row (the last is K66), measured as above, sites `MemoryDevice.cs`, `Device.cs`, `SimpleDevice.cs`.
- `docs/architecture/devices/the-memory-device/altering-a-table.md` covers the K66 mechanism; a rolled-back drop belongs beside it. Either a short section there (then consider renaming it, which is a separate commit) or a sibling page `dropping-a-table.md` linked from the parent `the-memory-device.md` and from `docs/README.md` if that index lists the set. Run `python tools/docs-size-check/check_size.py` and the docs link check afterwards.
- Migration notes: K66 added none for the same kind of fix (a rollback that now restores what it always claimed to). Decide by the rule in `tools/docs-migration-notes/README.md`; if an entry is warranted it belongs on the D4-behaviour page with a `nothing literal - ` look-for.

## TODO

- Add the drop-deferral hook to `Schema.DeviceSession.Execute` (default unchanged) and keep `ApplicationTransactionDeviceSession` on the default behaviour.
- `MemoryDeviceSession`: pending-drop record in the `DropTableNode` arm (in a transaction, not in rollback); clear the record on the restoring create; release pending drops at the next outermost begin, after `AfterCatalogRollback`'s reconciliation when out of transaction, and in `Dispose`; `NOTE:` on the held storage.
- `SimpleDeviceSession`: keep the dropped header aside; on a create during rollback give it back and do not delete the file; skip header-less table variables in the auto-save loop.
- Check `FrontendDeviceSession`'s create arm under a restore.
- Coverage blocks as listed under *Tests*, manifest entry, build, run the targeted filters.
- K67 row; architecture text; migration-note decision; size and link checks.
