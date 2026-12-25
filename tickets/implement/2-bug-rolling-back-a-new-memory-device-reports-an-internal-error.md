description: When a script creates an in-memory storage device and then fails, the user sees an internal error about the rollback instead of the reason the script failed. Undoing such a script on purpose reports an error too.
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/DAE.Server.Tests/ColumnChangeRollbackTest.cs
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
difficulty: easy
repro: verified
----
# Rolling back a transaction that created and used a memory device reports an internal error

Found while working on `bug-a-type-with-a-constraint-and-a-special-value-cannot-be-dropped`, where it hid the real error of the coverage script `DML`. It has a cause of its own, and an ordinary failed script reaches it.

## Reproduction

Run 2026-12-25 at `63b69b19` with `dataphor d4 run --in-process`, an empty library folder and a new catalog:

```
begin
	Execute('create device D class "System.MemoryDevice";');
	Execute('create table X in D { ID : Integer, key { ID } };');
	Execute('insert row { 1 ID } into X;');
	raise Error('the real cause');
end;
```

The error reported first is *Exceptions occurred during rollback: System.NullReferenceException*, with a stack trace; *the real cause* comes second.

| Variation | Result |
|---|---|
| as above | the internal error hides the real one |
| the same with `BeginTransaction()` before and `RollbackTransaction()` in place of the `raise` | the rollback fails with *A nil was encountered where a value was expected* |
| the device created but no table made or used in it | correct: only the real cause |
| the device and table created by earlier, committed statements | correct: only the real cause |

## Cause

`ServerProcess.InternalRollbackTransaction` rolls back the device sessions, then the catalog, and then calls `AfterCatalogRollback` on each device session it rolled back. Undoing the catalog undoes the start of the new device (`StartDeviceInstruction.Undo`), and stopping a device disposes its sessions (`CatalogDeviceSession.InternalStopDevice`). The third step then calls a disposed session, whose `_transactions` is null, and `DeviceSession.InTransaction` throws.

## Fix

In the loop that calls `AfterCatalogRollback`, skip a session the catalog's undo has disposed. A disposed session removes itself from the process's `DeviceSessions` list, so membership is the test:

```csharp
if (DeviceSessions.Contains(deviceSession))
	deviceSession.AfterCatalogRollback();
```

This is right for every device class, not only the memory device: the device no longer exists, so it has no state to bring back into step. Tried in a separate worktree: both failing variations are then correct (the `raise` reports only the real cause, and the explicit rollback succeeds), the last row of the table is unchanged, and `RolledBackDropTest` and `GeneratedOperatorDropTest` pass.

## TODO

- Make the change, with a comment giving the reason.
- Add a test with the script above that requires the reported error to be *the real cause* and no rollback error, and the explicit-rollback form to succeed. `ColumnChangeRollbackTest` already covers `AfterCatalogRollback`; put it there or in `RolledBackDropTest`, whichever fits better.
- Build, then run `ColumnChangeRollbackTest`, `RolledBackDropTest`, `CatalogRollbackSnapshotTest` and `DeferredDeviceStopTest`, side by side as separate processes.
