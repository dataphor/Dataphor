description: Undoing a transaction that changed the uniqueness rules or sort orders of an in-memory table used to restore the table's definition but not its internal copies, so the table could no longer be read. The in-memory device now rebuilds its copies after the definition has been restored.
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

## Review findings

Reviewed the diff of `ticket(implement): bug-rolling-back-an-alteration-leaves-a-memory-table-unreadable` before the handoff.

**Checked, and correct:**

- **Ordering of the undos.** `ServerProcess.InternalRollbackTransaction` rolls back the non-catalog sessions, then the catalog session, then calls `AfterCatalogRollback` on the sessions that held the level. `Schema.DeviceSession.BeginTransaction` pushes the level before `InternalBeginTransaction`, so `Transactions.Count == 1` there is the outermost begin; `RollbackTransaction` pops before the hook runs, so `!InTransaction` in the override's `finally` is the outermost rollback. The partial-begin path (`RollbackBegunParticipants`) needs no hook: nothing in a level that failed to begin can have altered a table.
- **Derived sessions.** `SimpleDeviceSession` (commit does its save after the base commit, so clearing on begin rather than commit is right: a failed commit leaves the level open for the rollback that needs the record), `FrontendDeviceSession` (no transaction overrides) and `ApplicationTransactionDeviceSession` (no base call at begin; stale entries only cost a no-op reconcile, as the handoff said). `CatalogDeviceSession` is also a `MemoryDeviceSession` and is never sent the hook; that is what the old code did too, and the summary on `AfterCatalogRollback` now says so (below).
- **Nested levels, measured** with `dataphor d4 run --in-process` over a copied library folder: in one block, an outer `drop key { A }`, an inner insert rolled back, an inner `create order { A desc }` plus insert committed, then the outer level rolled back, gave counts 2 / 3 / and finally 3 rows with `Count(T where A = 2)` = 1 after a further insert - the key came back and the rows undone at each level are right. A table created inside the rolled-back transaction, altered and rolled back, and then created again under the same name, also works.
- **Columns cannot drift under the reconcile** (the memory device refuses column alterations, `NativeTable.Reconcile` remarks), so the hook cannot meet a row type it was not built for.
- **Error handling** matches the neighbouring loops (log, keep the last error, rethrow). The double logging the handoff named is real and minor; left as it is.
- **Tests.** The four `Orders.d4` blocks each reproduce one arm, were shown failing before the C# change by the implementer, and assert behaviour rather than implementation; none cut. No new test added: nothing found in review is a defect of this change.
- **Docs.** The split of `the-memory-device.md` into the child page `the-memory-device/altering-a-table.md`, the `docs/README.md` index line, K66 and the K65 cross-reference, the migration-notes entry (with its `pages.tsv` line and the 391 count) all read correctly against the code. `check_paths.py`: 0 findings after this review's edits.

**Fixed inline (minor):**

- The summary of `Schema.DeviceSession.AfterCatalogRollback` (`src/engine/DAE/Schema/Device.cs`) said it is called on each session the process rolled back; the catalog device session is rolled back and not called. It now says "each device session other than the catalog device session".

**Filed:**

- `backlog/bug-rolling-back-a-drop-empties-a-memory-table` (repro verified, severity corruption, likelihood unusual). Met while probing: a `drop table` of a memory table rolled back brings the table back with no rows and no error, with or without row changes earlier in the transaction. Not caused by this change - the `DropTableNode` arm and the catalog's `DropDeviceTableInstruction` undo are untouched - but the same family as K66 (the memory device takes no part in the catalog's undo of DDL), and the ticket points at `AfterCatalogRollback` as one possible seam. Backlog rather than fix because it is almost certainly 3.1 behaviour and needs new bookkeeping to keep a dropped table's rows.

**Considered, not filed:**

- A top-level statement whose implicit transaction is rolled back after a refused alteration goes through the same `InternalRollbackTransaction`, so the same hook; not measured, as the handoff said (the CLI ends a script at its first run-time error). No tripwire: the path is the one already covered.
- Probing also showed that `BeginTransaction()` and `RollbackTransaction()` written as separate top-level statements in a `d4 run` script do not roll back the statement between them (a row inserted there survives, and `TransactionCount()` reads 1 in the next block). That is how the CLI runs each statement in an implicit transaction, not this change; probes for this review used one `begin ... end` with `Execute`/`Evaluate` for statements after DDL. Recorded here only, as a note for the next person driving the engine by hand.
- No conditional concerns worth a tripwire beyond the `NOTE:`s the implementer already placed (lazy reconcile declined, the refused-and-committed case owned by `blocked/refused-alteration-keeps-the-new-definition`).

**Tests run** after `dotnet build Dataphor.slnx` (0 errors), once, exit 0: `dotnet test tests/DAE.Server.Tests --no-build --filter` naming the implement set plus the ring around it - the coverage scripts `Orders`, every `Transaction.*`, `ApplicationTransactions`, `DistributedTransactions`, every other script that alters a table (`ForeignSuperKeysAndConstantReferences`, `SecurityLibrary`, `Tables`, `TransitionConstraintWithNamedRowVariables`, `TransitionConstraints`), `SessionAndProcessScopedTables`, and the fixtures `CatalogRollbackSnapshotTest`, `AlteredKeyEnforcementTest`, `ApplicationTransactionTest`, `ColumnChangeRollbackTest`, `ConnectionTransactionLevelTest`, `DeviceClassAttributeRollbackTest`, `ImplicitTransactionSwitchTest`, `MemoryDeviceConcurrencyTest`, `PartialCommitTest`, `TransactionBeginTest`, `LibraryDropTransactionTest`, `ServerLinkUserRollbackTest`: 193 total, 188 passed, 5 skipped (the `Transaction.Atomicity` fragments and `needs-database-server` entries, and the known `Transaction.Isolation.Run`), 2 m 13 s. The review's only code edit is a comment, so nothing was rerun after it beyond `dotnet build src/engine/DAE/DAE.csproj`. Part commands not run: the change does not touch build infrastructure, the compiler or the coverage runner.
