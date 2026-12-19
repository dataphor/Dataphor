description: On the device that keeps each table in a file, dropping a table and creating a new one with the same name in one transaction, then rolling back, used to delete the old table's file; the fix moves the file aside instead, and two more defects found on the way (rows lost when the drop's transaction was the first to use the table since a restart, and a crash when stopping the server) are fixed with it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SimpleDevice/Source/SimpleDevice.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Server/Engine.cs, tests/DAE.Server.Tests/RolledBackDropTest.cs, tests/DAE.Server.Tests/DeviceShutdownTest.cs, docs/architecture/devices/the-memory-device/dropping-a-table.md, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-transactions.md
repro: verified
----
## What was done

Three defects, each with a reproduction that failed before its fix (observed 2026-12-18 in the implement stage, `ticket(implement): bug-a-rolled-back-drop-and-create-empties-a-simple-device-file`).

- **The drop-and-create file (K67 tail).** On the simple device (`SimpleDevice.SimpleDevice`) a user `create table` deleted any file of its name, which in a transaction that had dropped a table of that name was the dropped table's file; a rollback then gave the old table back with no file. `SimpleDeviceSession` now keeps, per deferred drop, a `DroppedHeader` (header, whether the table had been read at the drop, whether a later create claimed the file, and where it was moved). The create moves the file to `<file>.<guid>.dropped` (`ClearFileFor`); the undo of the drop moves it back and, where the table had not been read at the drop, takes the name's "loaded" mark off (`GiveBack`, `SimpleDevice.ForgetLoaded`); the release after the transaction deletes what is left (`ReleaseDroppedTables`, logged rather than thrown).
- **A table first referred to inside the dropping transaction lost its rows (memory device).** The catalog loads a table at its first reference since start by sending the device a create in a loading context; `MemoryDeviceSession` recorded that as a create by the transaction, so the drop freed the rows. `CatalogLogsDefinitionChange` now gates both the record of creates and `DefersDrop`.
- **Server stop crashed with a stack overflow (K68).** `Engine.StopDevices` stopped the catalog device first, and the simple device's stop compiles against the catalog to save unsaved tables, restarting the catalog device recursively. The catalog device is now stopped last.

Tests: `RolledBackDropTest` gained three cases (drop-and-create rolled back across a restart, the same committed, and the first-reference drop rolled back); `DeviceShutdownTest` is new (rolled-back insert, stop, restart).

## Review findings

**Read first:** the implement diff (`ticket(implement): bug-a-rolled-back-drop-and-create-empties-a-simple-device-file`), then the handoff, then the surrounding code in `SimpleDevice.cs`, `MemoryDevice.cs` (release points, `AfterCatalogRollback`, `_droppedTables`) and `Engine.cs`.

**Correctness, checked by reading and found sound:**
- Release order on an outermost rollback: `ReleaseDroppedTables` runs from `AfterCatalogRollback`, i.e. after the catalog's undo has called `GiveBack`, so a set-aside file is deleted only once nothing can give it back. On commit it waits until the session's next outermost begin or close, as the memory device's kept storage does.
- Rollback order: the catalog undoes the new table's create (a drop received in rollback, which removes its header by name) before it undoes the drop, so `GiveBack` adds the old header to a free name and its move overwrites any file the new table saved.
- Nested levels, traced by hand: drop at the outer level and create at a nested one, with the nested level committed or rolled back and the outer either way; and drop, create, drop, create of one name in one transaction. In each the claimed entry is skipped by later creates (`ClaimedFile`), the file the outermost undo restores is the original, and a commit deletes it. No new test: the paths reuse the two branches the existing cases exercise.
- Loaded marks: a mark kept by name means a new table read inside the transaction marks the dropped one too; `GiveBack` undoes that only when the old table was not read at the drop, and where it was read the kept storage holds its rows. The implementer's check (removing the `ForgetLoaded` call fails the rolled-back case at its third assertion) stands.
- A committed drop followed, before the next begin, by an out-of-transaction create of the same name finds the still-held unclaimed entry and moves the file aside instead of deleting it; the release then deletes it. Same end state as a delete; left as is.
- `CatalogLogsDefinitionChange`: a drop in a loading context (constraint-check tables, library unloads) was never logged by the catalog, so nothing could give it back; freeing it at once is what a deferral would have ended in. The catalog device is a memory device too and is covered by the same gate; the regression set below exercises it on every statement.
- Engine stop: one stop loop in the tree (`grep device.Stop(`); the order among the other devices is unchanged (catalog order), the set stopped is unchanged, and iterating a copied list also stops the loop from walking the catalog while a device's stop touches it.

**Minor, fixed in this pass:**
- `docs/migration-notes/d4-transactions.md`: the K67 entry now says the simple device moves a dropped table's file to `<Library>.<Table>.dat.<32 hex digits>.dropped` for the length of the transaction, and that an abrupt stop leaves it behind holding the dropped table's last-saved rows. An operator or a backup script sees that file in the data folder, which the implementer's "no migration note" did not account for; it is also how someone would recover the rows after such a crash.

**Tripwires recorded:**
- `GiveBack` in `SimpleDevice.cs`: a refused file move (file held open by another program) fails the catalog's undo of the drop. `NOTE:` at the site.
- The abrupt-stop case at `ClearFileFor`: the implementer's `NOTE:` stands.

**Major:** none. Nothing found that needs a ticket.

**Considered and left alone:**
- A table created and rolled back at a nested level after it saved a file (only through the explicit `BeginUpdate`/`EndUpdate` operators, since autosave runs at the outermost commit) leaves that file at the table's name; this predates the change and the next create of the name deletes it.
- Case-insensitive file-name matching (`IsSameFile`): the implementer's judgement is right for Windows, where two names differing only in case are one file.
- Another session creating a table of the same name while this session holds the drop: the memory device gives no isolation between transactions at all (accepted-tradeoff `NOTE:` in `MemoryDevice.cs`, `debt-memory-device-transaction-isolation`).
- The `Engine.StopDevices` two-list collection could use the engine's `_catalogDevice` reference instead; matching by type is equivalent and does not depend on that field being set, so left as written.

**Tests:** all four new cases reproduce a defect or pin the commit direction of the new file handling; none restates the implementation or tests a mock. None cut, none added.

**Docs:** `dropping-a-table.md` (1,250 words) and `known-defects.md` K67/K68 read against the code and accurate. `check_size.py`, `check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage`, `check_paths.py` and `check_notes.py` all clean after the edit.

**Ran (once, after the migration-note edit; the later `NOTE:` is a comment and the simple-device project rebuilt clean):** `dotnet build Dataphor.slnx` (0 errors), then `dotnet test tests/DAE.Server.Tests --no-build --filter` over `RolledBackDropTest`, `DeviceShutdownTest`, every `Transaction.*` script, the constraint and transaction scripts that create constraint-check tables in loading contexts (`Constraints`, `DeferredConstraint*`, `TransitionConstraint*`, `SerializationConstraints`, `ApplicationTransactions`, `DistributedTransactions`), and the fixtures whose servers stop and restart or carry the simple or Frontend device (`MemoryDeviceConcurrencyTest`, `LibraryDropTransactionTest`, `LibraryUpgradeRestartTest`, `LibraryAttachTest`, `StoreRebuildWorkflowTest`, `CliCatalogCommandTest`, `CliLibraryCommandTest`, `FrontendClientTypesTest`, `DeferredDeviceStopTest`, `ShippedHostExecutableTest`, `OutOfProcessProtocolTest`, `AlteredKeyEnforcementTest`, `ObjectIDPerEngineTest`): 117 passed, 4 skipped (the SQL Server `Transaction.Atomicity` scripts and the recorded `Transaction.Isolation.Run` known failure), 0 failed, 4 m 16 s. The stop-order change runs in every server teardown, but it is not a build, test-infrastructure or compiler change, so the part commands were not run; CI runs the whole suite on the push.
