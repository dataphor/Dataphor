description: On the device that keeps each table in a file, dropping a table and creating a new one with the same name in one transaction, then rolling back, used to delete the old table's file; the fix moves the file aside instead, and two more defects found on the way (rows lost when the drop's transaction was the first to use the table since a restart, and a crash when stopping the server) are fixed with it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SimpleDevice/Source/SimpleDevice.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Server/Engine.cs, tests/DAE.Server.Tests/RolledBackDropTest.cs, tests/DAE.Server.Tests/DeviceShutdownTest.cs, docs/architecture/devices/the-memory-device/dropping-a-table.md, docs/modernization-plan/known-defects.md
repro: verified
----
## What changed

Three defects, one of them the ticket's and two met on the way. Each has a reproduction that failed before its fix (observed, 2026-12-18).

### 1. The drop-and-create file (the ticket's defect, K67 tail)

The simple device (`SimpleDevice.SimpleDevice`) stores each table in `<instance>/Data/<Library>.<Table>.dat`. A user `create table` deletes any file of that name so that a new table does not read an old table's rows. When the same transaction had dropped a table of that name, the file it deleted was the dropped table's, so a rollback gave the old table back with no file.

`SimpleDeviceSession` (in `SimpleDevice.cs`) now keeps, for each drop it defers, a private `DroppedHeader` holding the header, whether the device had read the table's file by the time of the drop (`WasLoaded`), whether a later create took the file over (`ClaimedFile`), and where it put it (`AsidePath`).

- **User create** (`ClearFileFor`): if this session holds an unclaimed dropped entry with the same file name (latest first, compared ignoring case because Windows file names do), the file is moved to `<file>.<guid>.dropped` and the entry records it. Otherwise the file is deleted as before.
- **Undo of the drop** (`GiveBack`): the header goes back; if the entry claimed the file, the set-aside file is moved back over anything the new table saved meanwhile, or, where there was nothing to set aside, whatever is at the real name is deleted. If the table had not been read at the drop, its name's "loaded" mark is removed (`SimpleDevice.ForgetLoaded`, new and `internal`). The mark is kept by name, so a read of the new table marks the old one too, and without this the restored file was never loaded. The ticket had only inferred that from the code. I confirmed it by removing the call: the test then fails at its third assertion.
- **Release** (`ReleaseDroppedTables`, at the session's next outermost begin, the end of an outermost rollback, and session close; never at the commit): deletes remaining set-aside files. A failed delete is logged, not thrown. A leftover `.dropped` file is never read.
- A `NOTE:` tripwire at the move-aside site records the crash case: a server that stops abruptly mid-transaction leaves the file under the moved name and the old table comes back empty, which is the same loss as before.

### 2. A table first referred to inside the dropping transaction lost its rows (memory device, found here)

The fix above did nothing at first: the drop was never deferred. After a restart, the catalog loads a table from its store the first time a statement refers to it. It does this by sending the device a `create table` in a loading context. When that first reference was inside a transaction, `MemoryDeviceSession` recorded the load as a create made by the transaction, so the transaction's drop counted as a drop at the level that created the table. It freed the storage and forgot the undo log. Reachable with no create at all: restart, then begin, read a simple-device table, change it, drop it and roll back. The table came back empty in that server run while the device counted its file as read, so the next save would have overwritten the file.

The fix is in `MemoryDevice.cs`. A new private `CatalogLogsDefinitionChange` (in a transaction, not rolling back, not in a loading context) now gates both the record of creates and `DefersDrop`. The catalog logs no DDL in a loading context, so no rollback undoes such a create or drop. The other use of loading contexts, the transaction's internal constraint-check tables, is still freed at once: before this change only when the drop came at the same level as the create, now always, which is right because nothing can give those tables back.

### 3. Server stop crashed with a stack overflow (engine, found here, K68)

`Engine.StopDevices` stopped devices in catalog order, which put the catalog device first. `SimpleDevice.InternalStop` saves any table with unsaved changes by compiling against the catalog. That first catalog access started the stopped catalog device again, which needed a catalog device session, which started it again, until the process died. Reachable without any drop: one rolled-back insert on a simple-device table, then `Server.Stop()`, kills the process (measured with a probe at HEAD `ce66f03a`). The stop loop has been the same since 3.1. Fix #2 made it more reachable, because a rolled-back drop of a changed table now gives back a header that counts its changes. The engine now stops every other device first and the catalog device last, collected into a list before stopping. The set of devices stopped is unchanged; only the order changed.

## Tests added

- `RolledBackDropTest.ADropAndCreateOfTheSameNameRolledBackKeepsASimpleDeviceTablesFile`: the ticket's reproduction. The table is saved in one server run and not read in the next; the drop, the create, an insert and a read of the new table all run in one transaction, which is rolled back. Asserts that the old file still exists, has the same length, that no other probe file is left, that the old rows are there in this run, and that they are there after a restart. Before the fixes it failed at the first assertion. With only fix #1 it still failed there, which is how #2 was found.
- `RolledBackDropTest.ADropAndCreateOfTheSameNameCommittedLeavesOnlyTheNewTablesFile`: the same transaction committed. Only the new table's file is left (the set-aside file is deleted at session close), and after a restart the new table holds only its own row. This covers the commit direction of the move-aside. It passed before the change too, since the old code deleted the file; it pins that the replacement still does.
- `RolledBackDropTest.ADropRolledBackInTheTransactionThatFirstReadTheTableKeepsItsRows`: reproduction for #2 (restart, then in one transaction read, insert, drop, roll back). Failed before #2.
- `DeviceShutdownTest.TheStopSavesASimpleDeviceTableWithChangesNotYetSaved` (new fixture, class name starts with `D`, so the `[ABD-K]` part): reproduction for #3 (rolled-back insert, stop, restart, rows intact). Before #3 the test host crashed.
- The two existing cases were refactored only: the setup script and `TheTablesFile` are shared, and `RollBackAtTheOutermostLevel` / `CommitAtTheOutermostLevel` go through one `RunAtTheOutermostLevel`.

## Tests run (implement stage, targeted)

- `dotnet build Dataphor.slnx`: 0 errors. The CA2022 warning in `SimpleDevice.LoadTable` predates this change.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RolledBackDropTest|FullyQualifiedName~DeviceShutdownTest|Name~Transaction.RolledBackDrop"`: 8 passed (both fixtures, the `Transaction.RolledBackDrop` coverage script and its parser-corpus case).
- `--filter "Name~Transaction.|FullyQualifiedName~MemoryDeviceConcurrencyTest|FullyQualifiedName~LibraryDropTransactionTest|FullyQualifiedName~LibraryUpgradeRestartTest|FullyQualifiedName~AlteredKeyEnforcementTest|FullyQualifiedName~DeferredDeviceStopTest|FullyQualifiedName~ObjectIDPerEngineTest"`: 45 passed and 4 skipped. The skips are the `Transaction.Atomicity` SQL Server scripts and the recorded known failure of `Transaction.Isolation.Run`.
- Docs: `check_size.py` (the architecture page is 1,250 words), `check_links.py docs --installed-set ... --index-coverage` and `check_paths.py` are all clean.

## For the reviewer: where to widen

- **The engine stop order (#3) runs in every test that stops a server**, so a regression would show up in teardowns anywhere. I ran only the restart-heavy neighbours above. Review should decide whether that is the "cuts across everything" case that calls for the part commands. At minimum, run the fixtures that host servers through `HostedInstance` / `OutOfProcessInstance` and the Frontend fixtures (the Frontend device is a memory device whose stop I did not run).
- **The memory device change (#2)** touches every memory-device create or drop in a loading context. Coverage scripts beyond `Transaction.*` that create constraint-check tables (transition constraints, for example `TransitionConstraints*`) are the neighbours to run.
- Matching file names ignoring case is a judgement call: D4 names are case-sensitive, but two names differing only in case share one file on Windows. Ordinal matching would fall back to the old delete in that edge case.
- Not covered, deliberately: two simple devices sharing one data directory; a create of the same name in another session while this session holds the drop (the memory device gives no isolation between transactions anyway, see `debt-memory-device-transaction-isolation`); the crash tripwire above.

## Documentation

- `dropping-a-table.md`: the "free at once" list gained the loading-context drop, there is a paragraph on the create record, and the simple-device paragraph that named this ticket is replaced with the move-aside and loaded-mark behaviour. The old sentence saying the session forgets the undo log "in both cases" was inaccurate for the rollback case and is corrected.
- `known-defects.md`: K67's closing *Not covered* sentence is replaced with the drop-and-create fix and the loading-context arm. New row **K68** for the stop crash.
- No migration note. An application sees these changes only as its data surviving a rollback and the server stopping cleanly. No compatibility surface moved: class names, formats and error codes are the same. `DefersDrop`'s answer changed in loading contexts, but that member is new in 4.0 (K67), so no 3.1 extension uses it. The existing K67 note in `docs/migration-notes/d4-transactions.md` already promised that a simple-device table comes back with its rows, and that is now true for this shape too.
