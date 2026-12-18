description: If someone changes the uniqueness rules or sort orders of an in-memory table inside a transaction and then undoes the transaction, the table's definition goes back to what it was but its internal copies do not, and reading the table then fails. The fix has the in-memory device bring its copies back into step after the definition has been restored.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/devices/the-memory-device.md, docs/modernization-plan/known-defects.md
repro: verified
----
## What is wrong

A table on the in-memory device keeps one tree of rows per order it can be read in. The trees are derived from the table's definition (`NativeTable.AccessPaths`), and an `alter table` brings them back into step with it: the `AlterTableNode` arm of `MemoryDeviceSession.InternalExecute` calls `NativeTable.Reconcile`. Rolling the alteration back restores the definition - the catalog session undoes each key and order it attached or detached (`AttachKeyInstruction`, `DetachKeyInstruction`, `AttachOrderInstruction`, `DetachOrderInstruction`, `SetKeyFlagsInstruction` and the metadata instructions in `CatalogDeviceSession`) - but nothing tells the device, so the trees stay as the alteration left them while the definition again offers an order none of them can be read in.

## Measured (2026-12-18, HEAD `3fa15dbe`, `dataphor d4 run --in-process` over a copied library folder, no database server)

Each script is one `begin ... end` statement, so each `BeginTransaction()` is nested inside the batch's implicit transaction - the same shape a coverage script has.

- `create table T1 in System.Temp { A : Byte, B : Byte, key { A }, key { B } }` holding `(1,1)`, `(2,2)`; `BeginTransaction(); alter table T1 { drop key { A } }; RollbackTransaction();` - then `Count(T1)` and an insert of `(3,3)` both fail with *Table "General.T1" keeps no access path that can be read in order { A asc include nil }.*
- `create table T2 in System.Temp { A : Byte, B : Byte, key { A }, order { B } }` holding `(1,2)`, `(2,1)`; `drop order { B }` rolled back the same way - `Count(T2)` gives 2, and a cursor over `T2 order by { B }` fails naming `{ B asc, A asc }`.
- The same declaration as T2, with row changes **after** the alteration inside the transaction: `alter table T5 { drop order { B } }; insert table { row { 3 A, 0 B } } into T5; delete T5 where A = 1;` then `RollbackTransaction()` - the read `order by { B }` fails the same way. This is the shape that pins the ordering problem below, because the row undo has work to do against the altered trees.
- An alteration that fails after the device has done its part: over `{ A, B, C, key { A }, key { B } }` holding `(1,1,1)`, `(2,2,1)`, `alter table T3 { drop key { A }, create constraint Never A > 100 }` is refused with error 104164 (the constraint is checked by `AlterTableNode.InternalExecute` after its last device call); after `RollbackTransaction()` the read `order by { A }` fails naming `{ A asc include nil }`.

Rolling back an alteration that only *added* an order is harmless today - it leaves a tree that is maintained and never read - and becomes correct under the fix as well.

## Why it happens: the order of the two undos

`ServerProcess.InternalRollbackTransaction` rolls back every device session except the catalog's first, then the catalog device session last (the comment there says why). For the memory device that means:

1. **The row undo runs first.** The base `Schema.DeviceSession.RollbackTransaction` replays the logged inserts, updates and deletes in reverse (`Device.cs`, `InternalRollbackTransaction(DeviceTransaction)`), then calls `MemoryDeviceSession.InternalRollbackTransaction`, which does nothing. At that moment the definition is still the altered one and the trees match it, so the row undo is correct and leaves exactly the rows the table held before the transaction.
2. **The catalog undo runs second** (`CatalogDeviceSession.InternalRollbackTransaction`), restoring the keys, orders and key flags. Nothing reaches the device after this.

So the trees must be derived again **after the catalog undo**, from the rows the row undo left. Doing it in the device's own rollback is too early (the definition is still altered), and doing it before the row undo would replay the log against trees that no longer match the definition the rows were written under. After both undos, the rows satisfied the restored definition before the transaction began, so the reconcile cannot be refused.

## The fix

**A hook after the catalog undo.** Give `Schema.DeviceSession` a `protected internal virtual` method, no-op by default, that `ServerProcess.InternalRollbackTransaction` calls on each non-catalog device session it rolled back, **after** `catalogDeviceSession.RollbackTransaction()` - something like `AfterCatalogRollback()`. Collect and log errors the way the loop above it does (`exception = E; ServerSession.Server.LogError(E);`), so one session's failure does not stop the others and the first is rethrown at the end. Call it whether or not the catalog session held the ending level: the memory device's override is a no-op where nothing changed. Adding a virtual with an empty default changes nothing a custom device extension sees, so no migration note; say so in the handoff.

**The memory device remembers what it altered.** In the `AlterTableNode` arm of `MemoryDeviceSession.InternalExecute`, record the table variable (a set, per session) **before** calling `Reconcile`, and only while `InTransaction` - before, so that an alteration whose reconcile was refused (error 104241) is also reconciled after a rollback; that one is then a no-op, because its trees never moved. The `MemoryDeviceSession` override of the hook reconciles every recorded table variable whose native table is still there (`GetTables(tableVar.Scope)`, under the `tables` lock, exactly as the `AlterTableNode` arm does; a table dropped in the transaction may be absent or freshly recreated by `CreateDeviceTableInstruction` - reconcile whatever is there). Clear the set when the outermost transaction ends, on commit (`InternalCommitTransaction`) and after the hook at the outermost rollback; keep it across a nested commit and a nested rollback. Reconciling a table whose definition already matches its trees derives the access paths, finds them equal and does nothing (`NativeTable.InternalReconcile`), so the set does not need to be per transaction level - after a nested rollback, a table altered at an outer level is simply re-checked.

Mind that `CatalogDeviceSession` derives from `MemoryDeviceSession`. The `ServerProcess` loop skips the catalog session when it calls the hook, and the catalog's own tables are not altered by applications, but check that nothing in the catalog session's commit/rollback overrides fails to call the base where the set is cleared.

`ApplicationTransactionDeviceSession`, `FrontendDeviceSession` and `SimpleDeviceSession` derive from `MemoryDeviceSession` too and get the fix with it.

**Rejected:** reconciling lazily, on each access, by comparing a table's trees with the definition. It would also cover the cross-process arm in the backlog ticket `bug-altering-a-memory-table-reaches-one-process`, but every scan would pay a derivation of the access paths (`NativeTable.AccessPaths` builds a list of orders and calls the compiler's clustering-order lookup), and no cheap change stamp exists on `Schema.TableVar` to gate it. Record this as a `NOTE:` beside the hook only if a reviewer would otherwise raise it again.

**Not in this ticket:** an alteration the device refuses, whose error is caught and whose transaction then commits - the catalog keeps the altered definition and the trees stay as they were. Nothing is rolled back there, so this hook never runs; it needs a decision about whether a failed `alter table` undoes its own catalog changes, which is the blocked ticket `refused-alteration-keeps-the-new-definition`. Rewrite the `NOTE:` on `NativeTable.Reconcile`, which today names this ticket for both halves, so that it describes only what is left and names that ticket.

## Reproduction (coverage script `Orders`)

Put the four shapes above in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, beside the alteration blocks (after `TestAlterDropOrder`, around line 610), in that script's style: a comment saying what failed and why, `create table ... in System.Temp`, then `BeginTransaction(); ... RollbackTransaction();` and the checks - `CheckCount`, `CheckCount('... where A = 2', 1)`, an insert that must succeed, and for each order the definition offers again a `CheckSupported('System.Temp', 'select T order by { ... }')` with `TestSearchable('T order by { ... }', 'T browse by { ... }')` - then `drop table`. For the failing-constraint shape use `CheckErrorCode('alter table ... ;', 104164)` inside the transaction. For the row-changes shape also check the rows themselves come back (the count, and that `A = 1` is there again and `A = 3` is not). Confirm each block fails at HEAD before the fix (see the "prove a coverage script fails at HEAD" route in memory, or simply run the script before making the C# change), then passes after. Extend the `Orders` entry's note in `tests/DAE.Server.Tests/coverage-manifest.json` with one sentence for this ticket; the status stays `pass`.

## Documentation

- `docs/architecture/devices/the-memory-device.md`, the paragraph on `NativeTable.Reconcile` (line 13): one or two sentences that a rollback reconciles again after the catalog undo, and why it must come after it. Run `python tools/docs-size-check/check_size.py`.
- `docs/modernization-plan/known-defects.md`: a new K row for this defect (next free number after K65) with the measurement above, and edit K65's last sentences, which name this ticket for both halves, so the refused-and-committed half names `refused-alteration-keeps-the-new-definition`.

## Tests to run (targeted, per the project rules)

After `dotnet build Dataphor.slnx`: `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name~Transaction.|FullyQualifiedName~CatalogRollbackSnapshotTest" --logger "console;verbosity=normal"`. Name the filters in the handoff.

## TODO

- Add the four reproduction blocks to `Orders.d4`; build; confirm they fail before the C# change.
- Add the no-op virtual hook to `Schema.DeviceSession` and call it from `ServerProcess.InternalRollbackTransaction` after the catalog rollback, on the non-catalog sessions it rolled back, with the loop's error handling.
- In `MemoryDeviceSession`: record altered table variables in the `AlterTableNode` arm (before `Reconcile`, only in a transaction); override the hook to reconcile them; clear the set at the outermost commit and rollback.
- Rewrite the `NOTE:` on `NativeTable.Reconcile` and the comment in the `AlterTableNode` arm to describe the new behaviour and the remaining refused-and-committed gap (naming `refused-alteration-keeps-the-new-definition`).
- Update the `Orders` manifest note, the memory-device architecture page and the known-defects table (new row, K65 edited).
- Build; run the targeted tests above; preserve tabs, CRLF and each file's byte-order mark.
