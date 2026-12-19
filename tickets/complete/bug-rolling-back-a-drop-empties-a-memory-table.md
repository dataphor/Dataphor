description: Dropping an in-memory table inside a transaction and then rolling the transaction back brought the table back with none of its rows, and on the file-backed simple device also deleted the table's data file; the rollback now gives the table back as it was before the transaction.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, libraries/SimpleDevice/Source/SimpleDevice.cs, libraries/Frontend/Source/Device/FrontendDevice.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Transaction.RolledBackDrop.d4, tests/DAE.Server.Tests/RolledBackDropTest.cs, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/devices/the-memory-device/dropping-a-table.md, docs/architecture/devices/the-memory-device.md, docs/README.md, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-transactions.md, tools/docs-migration-notes/pages.tsv, tickets/backlog/bug-a-rolled-back-drop-and-create-empties-a-simple-device-file.md
difficulty: hard
repro: verified
----
## What was wrong (K67)

A `drop table` of a table on the in-memory device (`System.Temp`, class `System.MemoryDevice`), rolled back, gave the table back empty and reported success; on a simple device (`SimpleDevice.SimpleDevice`) the rollback also deleted the table's `.dat` file. Three causes: the memory device freed the rows at the drop; the catalog's undo of a drop is a `create table` of the same table variable, which the memory device answered with a new empty table and the simple device by deleting the file; and `Schema.DeviceSession.Execute` forgot the undo log of the rows the transaction had changed in the table before the drop.

## What changed

**`Schema.DeviceSession` (`Device.cs`).** New `protected virtual bool KeepsUndoLogOfDroppedTable(TableVar)`, default `false`. `Execute` forgets the undo log for a `DropTableNode` only when it answers false, so every non-memory device behaves as before.

**`MemoryDeviceSession` (`MemoryDevice.cs`).**
- `KeepsDroppedTables` (virtual, true) - the opt-out. `CatalogDeviceSession` and `ApplicationTransactionDeviceSession` override it to false and keep today's behaviour exactly (the catalog's tables are never dropped in ordinary use; the application-transaction session answers drops itself).
- `InProcessRollback` (protected) - asked of the server process, not the session: by the time the catalog's undo reaches the device, the device session has already ended the level (at the outermost level it is in no transaction at all).
- `DefersDrop(tableVar)` - in a transaction, not in a process rollback, and not a drop at the level that created the table. A deferred drop leaves the `NativeTable` in its collection and records it in `_droppedTables`. The restoring create finds it through `EnsureNativeTable` (reference match) and takes it off the list.
- **Deviation from the proposed fix - drops at the creating level stay immediate.** The session records each table it creates in a transaction with its level (`_createdTableVars`; handed to the outer level on a nested commit, dropped on a nested rollback, cleared at the outermost end). A drop at that same level is undone only with the create, so it frees at once and forgets the table's undo log itself (`ForgetUndoOf`, by reference). Why: the existing `StreamValues` coverage script creates, fills and drops a table in one transaction and asserts that the drop gives back the streams the undo log held. Pure deferral broke that assertion, and the project rules forbid editing it. This also keeps the common create/fill/drop-a-temp-table-in-one-transaction pattern from holding memory until the next transaction.
- `KeepsUndoLogOfDroppedTable` answers `KeepsDroppedTables`: memory sessions never use the by-name removal. That removal would also take the log of an earlier table of the same name that was dropped in the same transaction and is waiting to be given back (including during a rollback, when undoing a create).
- Release (`ReleaseDroppedTables`, virtual): at the next outermost `InternalBeginTransaction`; at the end of `AfterCatalogRollback` when the session is no longer in a transaction (after the K66 reconciliation loop); and in `Dispose`, which now runs `EnsureTransactionsRolledback` first, because undoing the rows needs the kept storage. A `NOTE:` records that a committed drop holds its storage until the next begin or the session's close.
- **Found by `Orders` and fixed - the reconciliation skips tables still dropped.** `AfterCatalogRollback`'s K66 loop now skips a table still on `_droppedTables`, meaning one dropped at a level still open or whose undo failed. Without the skip, a nested rollback reconciled the kept storage of a table that an alteration the device refused (K65) had left with a definition its rows break, and the rollback failed.

**`SimpleDeviceSession`.** At a deferred drop the header is taken aside (`_droppedHeaders`). `HeaderFor` looks there first, by reference, because the undo of the rows bumps the time stamp on a header before the catalog's undo puts it back; before this change that lookup was `Device.Headers[tableVar]` and threw `KeyNotFoundException`. A create while `InProcessRollback` puts the kept header back (or a fresh one) and does not delete the file. The auto-save loop at the outermost commit skips table variables the device holds no header for. Headers are released alongside the memory storage.

**`FrontendDeviceSession`.** The create arm no longer clears the designers or document types, which would delete their file, while `InProcessRollback` is true. This change has no test: those tables are dropped only by unregistering Frontend.

## Tests added

- `Transaction.RolledBackDrop.d4` (coverage script, manifest `pass`). Nine blocks, all at a nested level because the harness wraps the script in an implicit transaction:
  - a plain drop rolled back, then read by key and inserted into;
  - an insert, update and delete before the drop (pins that the undo log is kept);
  - drop and create of the same name, rolled back (the old table comes back, not the new one);
  - a nested drop that commits under an outer rollback, and the reverse;
  - alter (drop order) then drop, rolled back, with `TestSearchable` (the K66 interaction);
  - a committed drop, after which a new table of the same name is empty;
  - a table created in an inner level that commits, then filled, dropped and rolled back at the outer level (pins `ForgetUndoOf` and the hand-off of created tables to the outer level);
  - a simple-device table with an insert and a delete before the drop (pins `HeaderFor`).
- `RolledBackDropTest` (NUnit, `tests/DAE.Server.Tests`):
  - `ADropRolledBackAtTheOutermostLevelGivesTheTableBackAsItWas` covers the outermost level, where the device session has left its transaction before the catalog's undo arrives.
  - `ADropRolledBackKeepsASimpleDeviceTablesFile` is the measured simple-device shape: rows saved by one server run, then dropped and rolled back by the next before the table is read, so the file is the only copy. It asserts that the file survives unchanged and that the rows read back from it.
- Each was checked to fail without its half of the fix, by temporarily toggling it and then restoring it:
  - `KeepsDroppedTables` set false: block 1 of the script and the outermost case fail.
  - `KeepsUndoLogOfDroppedTable` set false: the rows-before-the-drop block fails.
  - `ForgetUndoOf` disabled: the created-and-dropped block fails with *Native table value ... not found* during the rollback.
  - The SimpleDevice restore guard disabled: the file case fails with *deleted the table's file*.

## Tests run (all green, Debug)

`dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter` with these names:

- Targeted set: `Name=Transaction.RolledBackDrop|Name=Orders|Name=ApplicationTransactions|Name=Transaction.Atomicity.TestDAE|Name=StreamValues|FullyQualifiedName~RolledBackDropTest`, 7 passed.
- Wider ring, run once after the final design: the set above plus `ForeignSuperKeysAndConstantReferences` (known failure, matched), `LibraryAdministration`, `LibraryUpgrades`, `SecurityLibrary`, `Tables`, `TransitionConstraintWithNamedRowVariables`, `TransitionConstraints`, `DDL`, `DML`, `Devices`, `TestNetworkApplicationTransactions`, `ColumnChangeRollbackTest` and `CatalogRollbackSnapshotTest`. Result: 120 passed and 1 skipped (that known failure). The `StatementChangeCheck` teardown was clean.

**Review should widen.** Every memory-table drop inside a transaction now goes through this code, and every coverage script runs inside an implicit transaction, so the drops in all of them are affected. Suggested ring: both coverage-script part commands from `AGENTS.md`, plus the Frontend fixtures (`FrontendFixture`, `FrontendDerivationGoldenTest`, `FormCustomizationTest`), which use the Frontend device and its SimpleDevice store.

Docs checks run: `check_size.py` (0 over), `check_links.py docs --installed-set ... --index-coverage` (0 errors), `check_notes.py` (0 errors), `check_paths.py` (0 findings).

## Documentation

- K67 row in `docs/modernization-plan/known-defects.md`.
- New architecture page `docs/architecture/devices/the-memory-device/dropping-a-table.md`, a sibling of the K66 page, linked from `the-memory-device.md` and `docs/README.md`.
- Migration-note entry on `docs/migration-notes/d4-transactions.md`, with the extension advice: a custom `MemoryDeviceSession` subclass that acts on `CreateTableNode` should check `InProcessRollback`. Its `pages.tsv` line was added.

## Known gaps, for the reviewer to weigh

- **Simple device: drop and create of the same name in one transaction, then rollback.** The user's create deletes the shared file. Filed as `tickets/backlog/bug-a-rolled-back-drop-and-create-empties-a-simple-device-file` (repro static), with a `NOTE:` at `_droppedHeaders`.
- **A committed drop holds the table's storage** until the session's next outermost begin, or until the session closes. Recorded as a `NOTE:` at `_droppedTables`; it does not apply to a table the transaction itself created.
- **`Storage.Scope` `Session`/`Process` tables:** only the dropping session's or process's copy is kept, as with K66 (`bug-altering-a-memory-table-reaches-one-process`).
- **Untested paths:**
  - the release at `AfterCatalogRollback` after a catalog undo that failed;
  - the release in `Dispose` when transactions are still open;
  - a device stopped while a drop is pending (`ReleaseDroppedTables` checks that the table is still in its collection);
  - the Frontend guard;
  - a failed nested commit on the simple device, after which `_createdTableVars` holds harmless stale entries until the level ends.
- New protected members on `MemoryDeviceSession` (`KeepsDroppedTables`, `InProcessRollback`, `DefersDrop`, `ReleaseDroppedTables`) and on `Schema.DeviceSession` (`KeepsUndoLogOfDroppedTable`) are additions. No existing member changed signature.

## Review findings

Read `ticket(implement): bug-rolling-back-a-drop-empties-a-memory-table` in full before the handoff above, then the code it reaches: `ServerProcess.InternalRollbackTransaction` (order of device undo, catalog undo and `AfterCatalogRollback`; `InRollback` stays set until the level ends, which is what `InProcessRollback` depends on at the outermost level), `Schema.DeviceSession.RollbackTransaction`/`Dispose`/`RemoveTransactionReferences`, `NativeTables.IndexOf` (by reference, as the design needs), `Schema.Object.Equals` (by name), and `SimpleDevice.SaveTable`/`LoadTable`/`InternalStop`.

**Correctness - checked, no defect found.**
- Nested shapes traced by hand against the code: created at level 1 and dropped at level 2 (deferred, given back by the undo of the drop, then freed by the undo of the create, which arrives with `InProcessRollback` set and takes the immediate path); created at level 2 that commits, then dropped at level 1 (immediate, `ForgetUndoOf` removes the merged insert operations, and the rollback rebuilds an empty table only for the undo of the create to drop it). Both hold.
- The immediate drop received during a rollback keeps the undo log rather than forgetting it. Safe: a create undone by the rollback of level N was made at level N or deeper, so no level still open logged anything against that table variable.
- Simple device, drop and create of the same name then commit: the auto-save loop sees the old table's kept operations first, but `HybridDictionary`, `Headers.ContainsKey`, `Headers[...]` and `SaveTable`'s compile all go by name, so it saves the new table, which is the right outcome; the new table's own operations are then de-duplicated by name. No change needed.
- A simple-device table never read before a deferred drop has no memory storage to keep; the restoring create builds an empty `NativeTable`, and since `_loadedTables` never held it, the first read loads the file. `RolledBackDropTest.ADropRolledBackKeepsASimpleDeviceTablesFile` pins exactly this.
- `MemoryDeviceSession.Dispose` now rolls back before `base.Dispose`; a throwing rollback still pops its level (`Schema.DeviceSession.RollbackTransaction` ends the level in a `finally`), so the base's second call does not repeat it.
- All `MemoryDeviceSession` subclasses accounted for: catalog and application-transaction sessions opt out; Simple and Frontend opt in with their create arms guarded; the two test subclasses (`PartialCommitTest`, `TransactionBeginTest`) were in the run below.
- Non-memory devices: `KeepsUndoLogOfDroppedTable` defaults to false, so `Execute` behaves exactly as before for every SQL device.

**Design / aspect angles.** The new state (`_createdTableVars`, `_droppedTables`, `_droppedHeaders`) is per session, released at the three points the architecture page names, and each release site is guarded against a device stopped meanwhile. List scans are linear over lists that hold one entry per table dropped in the open transaction; not worth a tripwire. `KeepsUndoLogOfDroppedTable(TableVar)` ignores its argument in the only override - acceptable for a virtual hook. Comments are long but say why rather than narrate. `MemoryDevice.cs` grew by about 200 lines; the dropped-table bookkeeping is one contiguous block and could move into a nested helper if the file grows again, which is not a finding today.

**Tests.** Kept both new test files as they are: each block is the reproduction of one arm of the fix, and the implementer recorded that each fails with its half of the fix toggled off. Nothing cut, nothing added - no new defect was found that needs a reproduction.

**Tripwires.** None added. The two the implementer parked stand: the committed-drop memory hold (`NOTE:` at `_droppedTables` in `MemoryDevice.cs`) and the simple-device drop-and-create gap (`NOTE:` at `_droppedHeaders` in `SimpleDevice.cs`, filed as `backlog/bug-a-rolled-back-drop-and-create-empties-a-simple-device-file`, with severity, likelihood and tradeoffs set). Also noticed: session objects are dropped at disconnect by the server's long-lived system process, whose memory device session would hold a deferred drop until its next transaction begins - covered by the same `_droppedTables` note, so not recorded separately.

**Untested paths** the handoff lists (release after a failed catalog undo, release in `Dispose` with transactions open, a device stopped while a drop is pending, the Frontend guard, a failed nested commit on the simple device) were read rather than run; each is a guard or a release whose failure mode is holding memory longer or a no-op, not losing rows. No ticket.

**Docs.** Read `docs/architecture/devices/the-memory-device/dropping-a-table.md`, the link added to `the-memory-device.md` and `docs/README.md`, the K67 row, the `d4-transactions.md` migration-note entry and its `pages.tsv` line; they match the code. `check_notes.py` (0 errors) and `check_size.py` (0 over) re-run clean.

**Tests run** (Debug, after `dotnet build Dataphor.slnx`, exit codes read, all 0; no fixes made, so the ring ran once):
- Both coverage-script part commands from `AGENTS.md`, because every coverage script runs inside an implicit transaction and so every memory-table drop in every script now goes through this code: `[A-Ra-r]` 78 passed / 11 skipped; `[^A-Ra-r]` 53 passed / 9 skipped (the skips are the manifest's known-failure, fragment and needs-database-server entries).
- Fixtures: `RolledBackDropTest`, `PartialCommitTest` and `TransactionBeginTest` (both subclass `MemoryDeviceSession`), `FrontendDerivationGoldenTest` and `FormCustomizationTest` (the Frontend device over its simple-device store), `ColumnChangeRollbackTest`, `CatalogRollbackSnapshotTest`, `LibraryUpgradeRestartTest` and `StoreRebuildWorkflowTest` (simple-device tables across restarts and rebuilds): 150 passed.
