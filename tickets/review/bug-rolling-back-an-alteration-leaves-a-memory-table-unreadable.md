description: Undoing a transaction that changed the uniqueness rules or sort orders of an in-memory table used to restore the table's definition but not its internal copies, so the table could no longer be read. The in-memory device now rebuilds its copies after the definition has been restored; this needs a review.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/devices/the-memory-device.md, docs/architecture/devices/the-memory-device/altering-a-table.md, docs/README.md, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/tables-in-memory.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
repro: verified
----
## What was wrong

A table on the in-memory device keeps one tree of rows per order it can be read in, derived from its definition (`NativeTable.AccessPaths`), and an `alter table` re-derives them (`NativeTable.Reconcile`, from the `AlterTableNode` arm of `MemoryDeviceSession.InternalExecute`). Rolling the alteration back restored the definition (the catalog device session undoes its attach/detach instructions) and told the device nothing, so the table kept the altered trees while its definition again offered an order no tree served: reads and inserts failed with *Table "T" keeps no access path that can be read in order { A asc include nil }.*

## What changed

The order of the two undos is the whole point. `ServerProcess.InternalRollbackTransaction` rolls back every non-catalog device session first (the memory device's row undo runs there, against the still-altered definition and trees, which is correct), then the catalog device session. Re-deriving the trees has to come after both.

- **`Schema.DeviceSession.AfterCatalogRollback()`** (`src/engine/DAE/Schema/Device.cs`): new `protected internal virtual`, empty by default.
- **`ServerProcess.InternalRollbackTransaction`**: collects the non-catalog sessions for which `HoldsEndingLevel` was true (added to the list *before* their `RollbackTransaction()` call, so a session whose row undo threw is still told), and after the catalog rollback calls `AfterCatalogRollback()` on each, with the loop's existing error handling (`exception = E; LogError(E)`, last error rethrown - the same as the loops above it, not "first wins" as the ticket text said).
- **`MemoryDeviceSession`** (`src/engine/DAE/Device.Memory/MemoryDevice.cs`):
  - `_alteredTableVars`, a reference-equality `HashSet<Schema.TableVar>` (reference equality because `NativeTables.IndexOf` matches by reference).
  - The `AlterTableNode` arm records the table variable while `InTransaction`, **before** reconciling, so an alteration whose reconcile is refused (104241) is also covered (a no-op later).
  - The per-table reconcile moved into a private `ReconcileNativeTable(tableVar, manager)`, used by both the arm and the hook.
  - `AfterCatalogRollback` override reconciles every recorded table that still has a `NativeTable`, logging each failure and rethrowing the last; in a `finally`, clears the set when `!InTransaction` (outermost rollback). It is kept across nested rollbacks and nested commits; re-reconciling a table already in step is a no-op.
  - **Deviation from the ticket:** the set is cleared at the **outermost begin** (`InternalBeginTransaction` when `Transactions.Count == 1`), not at the outermost commit. Reason: `SimpleDeviceSession.InternalCommitTransaction` calls the base first and then saves its tables, and a failed save is followed by a rollback that needs the record. A cleared-on-begin set can hold stale entries between a commit and the next begin; nothing reads it in that window.
- **NOTEs:** the `NOTE:` on `NativeTable.Reconcile` now describes only what is left (a refused alteration that is caught and committed, owned by the blocked ticket `refused-alteration-keeps-the-new-definition`). A `NOTE:` on the override records the rejected lazy-reconcile alternative. The arm's comment points at the remaining gap.
- **No custom-extension migration note for the hook:** an empty virtual changes nothing an extension sees. The *behaviour* fix did get an application-facing entry on `docs/migration-notes/d4-language/tables-in-memory.md`, as every sibling memory-device fix did (with its `pages.tsv` line; the record count in `tools/docs-migration-notes/README.md` is now 391).

## Documentation

- `docs/architecture/devices/the-memory-device.md` was at 1,496 of its 1,500 words before this ticket, so the size rule forced a split: the alteration paragraph moved verbatim to the new child page `docs/architecture/devices/the-memory-device/altering-a-table.md`, which also carries the rollback section, and the parent keeps a one-sentence pointer. The child is listed in `docs/README.md`.
- `docs/modernization-plan/known-defects.md`: new row **K66**; K65's closing sentences now name K66 for the rolled-back half and the blocked ticket for the refused-and-committed half.

## Tests

Added: four blocks at the **end** of `Orders.d4` (not after `TestAlterDropOrder` as the ticket suggested, because the row-valued-column block after it says "the four blocks above" and would have been wrong). Each puts the alteration between `BeginTransaction()` and `RollbackTransaction()` inside one `begin ... end`:

- `TestAlterDropKeyRolledBack` - rolled-back `drop key { A }` (the clustering key): count, seek by `A`, insert, and both orders read.
- `TestAlterDropOrderRolledBack` - rolled-back `drop order { B }`: the restored order is read, before and after an insert.
- `TestAlterRolledBackWithRows` - the same drop followed by an insert and a delete in the same transaction: the rows come back exactly (count 2, `A = 1` present, `A = 3` absent) and the order reads. This pins the ordering of the two undos.
- `TestAlterRefusedRolledBack` - `alter table ... { drop key { A }, create constraint Never A > 100 }` refused with 104164 after the device's part (`CheckErrorCode`), then rolled back.

All four were confirmed failing before the C# change: the first through the NUnit runner (`Orders` failed naming `TestAlterDropKeyRolledBack`), and each of the four separately through `dataphor d4 run --in-process` over a copied library folder (errors naming `{ A asc include nil }`, `{ B asc, A asc }`, `{ B asc, A asc }`, `{ A asc include nil }`). The `Orders` manifest note gained one sentence; status stays `pass`.

Run after `dotnet build Dataphor.slnx` (0 errors), all exit 0:

- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name~Transaction.|FullyQualifiedName~CatalogRollbackSnapshotTest"` - 128 total, 124 passed, the rest skipped (fragments, `needs-database-server`, the known failure `Transaction.Isolation.Run`).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AlteredKeyEnforcementTest|FullyQualifiedName~ApplicationTransactionTest|FullyQualifiedName~ColumnChangeRollbackTest|FullyQualifiedName~ConnectionTransactionLevelTest|FullyQualifiedName~DeviceClassAttributeRollbackTest|FullyQualifiedName~ImplicitTransactionSwitchTest|FullyQualifiedName~MemoryDeviceConcurrencyTest|FullyQualifiedName~PartialCommitTest|FullyQualifiedName~TransactionBeginTest|Name=ApplicationTransactions|Name=DistributedTransactions"` - 48 of 48.
- Docs gates: `check_size.py`, `check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage`, `check_notes.py`, `check_paths.py` - all clean.

Suggested widening for review: the other coverage scripts that alter memory tables or drive the shared rollback path, and the device sessions that inherit from `MemoryDeviceSession` (`FrontendDeviceSession`, `SimpleDeviceSession` - their fixtures and the `Frontend`-using coverage scripts).

## Known gaps and things to look at

- **Not measured: an alteration refused as a top-level statement**, whose implicit transaction the engine rolls back. It goes through the same `InternalRollbackTransaction` and so the same hook, but `d4 run` ends a script at its first run-time error and a memory table's rows do not outlive the engine between runs, so the read could not follow in a CLI probe; no test covers it.
- **Application-transaction device sessions** (`ApplicationTransactionDeviceSession`) override `InternalBeginTransaction` and `InternalCommitTransaction` without calling the base, so their set clears only after an outermost rollback. Stale entries cost only a no-op reconcile.
- **Reconcile errors are logged twice** (in the override and again by `ServerProcess`), the same pattern as `Device.InternalRollbackTransaction(DeviceTransaction)`. A reconcile can only be refused if another transaction wrote to a shared (database-scope) table in between, which the memory device does not prevent; the refusal leaves the table as it was and surfaces from the rollback.
- **Half-committed levels:** the hook runs only on sessions that held the ending level. If a commit failed after the memory session committed but before the catalog did, the catalog rolls back and the memory session is not told. This is inside the half-committed territory the process already refuses work on; not handled here.
- **Still open, owned elsewhere:** copies in other sessions/processes for `Storage.Scope` `Session`/`Process` tables (backlog `bug-altering-a-memory-table-reaches-one-process`); a refused alteration that is caught and committed (blocked `refused-alteration-keeps-the-new-definition`).
