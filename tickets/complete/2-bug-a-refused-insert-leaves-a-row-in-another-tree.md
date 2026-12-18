description: When an in-memory table refused a new row because its values collided with a row already there, the refused row could stay behind in one of the table's internal copies. A refused insert now leaves the table exactly as it was, and so does a refused change to the table's definition, which used to lose the rows.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/NativeRowTree.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/tables-in-memory.md, docs/architecture/devices/the-memory-device.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
repro: verified
----
## What was wrong, and what was built

A table on the in-memory device keeps one tree of rows per order it can be read in, and an insert wrote the row to each tree in turn. Where a tree other than the first refused it (error 104241, which needs a key tagged `DAE.Enforced = "false"` whose promise the application breaks), the trees already written kept the row.

- `NativeTable.InternalInsert` now finds the row's place in every tree, raising for the first that already holds the key, before it writes to any. `PendingInsert` holds one tree's rows and position between the two passes, and `NativeRowTree` has a public `Insert` overload that writes at a position already found.
- An `alter table` that replaces trees now fills the new ones before it drops any old one, in both of its forms: `InternalRebuild`, where the order the rows are kept in changes (implement stage), and `InternalReconcile`, where only the other trees change (this review).

Recorded as K63 (extended) and K65 in the known defects, two entries on the migration-notes page `tables-in-memory.md`, and the memory-device architecture page. Three blocks of the coverage script `Orders` reproduce the three shapes: `TestUnenforcedInsertTrees`, `TestAlterRebuildRefused` and `TestAlterReconcileRefused`.

## Review findings

**Checked.** The implement diff, read before the handoff; both storage classes in full; every caller of `Reconcile` and every reader of the list of trees; the order in which `alter table` calls the device and changes the catalog; value ownership and disposal on each path of `PendingInsert`; the documentation and notes the change touches. Behaviour was measured through an in-process engine with no database server.

**Found and fixed here**

- **The same defect was still in the other half of an alteration, with a worse result.** `InternalReconcile` dropped the trees no longer wanted and then filled the new ones, so a refused row left a half-filled tree behind. Over `{ A, B, C, key { A }, key { C } tags { DAE.Enforced = "false" }, order { B, A, C } tags { DAE.IsClustered = "true" } }` holding three rows, two with the same `C`, `alter table T { drop key { A } }` was refused and `Count(T)` then gave **1**, with no error. It now gives 3. The block was not run as a script against the old engine: the same statements were run through the command-line tool before and after the fix.
- **The notes said the table's declaration goes back after a refused alteration. It does so only when the transaction is rolled back.** An application that catches the error and commits keeps the altered definition (measured on both declarations). K65, the migration note, the remark on `InternalRebuild` and the comment in `Orders.d4` are corrected, and the migration note now says to roll back.

**Found and added to an open ticket**

- `bug-rolling-back-an-alteration-leaves-a-memory-table-unreadable` gains two measured cases of the same disagreement between definition and trees: an alteration that fails on a later step, after the device has done its part, and is rolled back; and one the device refuses that is caught and committed. The second cannot be repaired by deriving the trees again, and the ticket says so. Neither is new with this change. The `NOTE:` on `NativeTable.Reconcile` names both directions.

**Looked at and left**

- Value ownership: a refused insert frees its own copies and a written one hands them to the tree. Correct by reading; no test covers it, as the handoff says, and none was added because only a stream held inside a row-valued or list-valued column would show it.
- A write that fails for a reason other than a duplicate key can still leave trees disagreeing. Already recorded by the `NOTE:` at `NativeTable.InternalInsert`; no new tripwire was needed.
- Speed: not re-measured. The review changed only the alteration path, not the insert path the handoff's timings cover.
- Tests: the two blocks the implement stage added each reproduce a defect, so none was cut.

**Tests run.** `dotnet build Dataphor.slnx`: 0 errors. One run, a ring wider than the implement stage's: its own set, plus the coverage scripts for constraints, cursors, sorts, application transactions, session tables, table operators and `Transaction.*`, and the fixtures for application transactions, cursors, rollback of catalog changes, copied and altered keys, value ownership and held plans. 194 passed, 4 skipped, 0 failed, exit code 0, 3 m 26 s. The skips are manifest-recorded ones: `MaximumRowCount`, `StreamAllocation`, `Transaction.Atomicity.Run` and `Transaction.Isolation.Run`. The three scripts that need a SQL Server were not selected. The documentation size, migration-note, link, path-hygiene, quoted-source and D4-example checks pass.
