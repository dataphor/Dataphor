description: When an in-memory table refused an update because the new values collided with a row already there, the row being changed disappeared. A refused update now leaves the table exactly as it found it, and two smaller faults in the same piece of code were fixed with it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeRowTree.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/tables-in-memory.md, docs/architecture/devices/the-memory-device.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
repro: verified
----
## What was wrong

A table on the in-memory device keeps one tree of rows per order it can be read in. An update that moved a row onto a key another row held, in a key tagged `DAE.Enforced = "false"`, was correctly refused with error 104241, but the tree had already removed the row it was moving, and trees written before the refusing one kept the change. An enforced key never gets this far: its constraint refuses the statement first.

## What was built

- `NativeRowTree.Update` looks for the new key (`ContainsKey`) before it removes the old entry, so one tree is unchanged by a refusal.
- `NativeTable.InternalUpdate` asks every tree (`CheckUpdatedKeys`) before it writes any, so the table's trees stay in agreement. The pass is skipped where only the clustered tree is written.
- An update to a value that sorts as equal but differs (`'abc'` to `'ABC'` under `CompareText`) now stores the new key as well as the new data.
- A row moved in a table all of whose columns are in its key now raises the same cursor events as a delete, so an open dynamic cursor further on no longer skips a row.

Five blocks in the coverage script `Orders` reproduce these; known defects K63 and K64, two migration notes and a paragraph on the memory-device architecture page record them. The insert half of the same rule is `bug-a-refused-insert-leaves-a-row-in-another-tree`.

## Review findings

**What was checked.** The diff of `ticket(implement): bug-a-refused-update-loses-the-row-it-was-moving`, read before the handoff; both changed source files with their callers (`NativeMap`, the cursor events in `RowTreeScan`, the cursor update and delete paths in `TableValue`); the five new test blocks; and every document the change touches.

**Correctness: no defect found.**

- *Key ownership on the new in-place path*: both callers already give up the new key after the call, and the old key is released as the delete path does. Routing nodes hold their own copies of keys and compare equal, so they need no update.
- *Agreement between trees*: run by hand through the in-process engine, 3,000 pseudo-random single-row updates over two tables of 400 rows, large enough to split nodes. One has four access paths, the other clusters on a declared order. 1,270 updates were refused, every one with 104241, and afterwards every order of each table gave the same row count and checksum.
- *Rollback*, which has no automated test: re-run by hand with a second tree on the table. An earlier change to the row, then a refused update, left `(1,10,0)(2,20,5)`, and `RollbackTransaction()` restored `(1,10,0)(2,20,0)`. No test was added, because the failure was a consequence of the lost row, which the new blocks pin.
- *Cursor events*: a table with every column in its key and one with a data column now give the same sequence when rows move under an open cursor, forwards and backwards.

**Minor, fixed in this pass.** The second migration note opened by saying a moved row no longer makes an open cursor skip another. That is true only of a row lying *before* the cursor's own. If the cursor's own row is moved or deleted, the cursor lands on the next row and a following `Next` passes it. The wording is narrowed and its `pages.tsv` key updated.

**Considered, not a defect.** That landing on the next row happens for deletes too. It is what the developer's guide documents for a dynamic cursor (*Using Cursors*, `Delete`: positioned as though by `FindNearest` on the deleted row), and this ticket did not change the file that does it. Nothing filed.

**Major: none**, so no ticket was filed. The one remaining arm of the rule, insert, already has one.

**Tripwires.**

- The check builds and compares keys that the writes then build again, measured by the implementer at about 14 % on a three-tree update that changes no key. Recorded as a `NOTE:` above `NativeTable.CheckUpdatedKeys`.
- An update that fails part-way for a reason other than a duplicate key is not covered. The implementer's `NOTE:` at the same site records it and was checked to be accurate.

**Tests under review.** All five blocks kept: each covers a distinct behaviour, and the clustered variant is the one that rules out reordering the writes as a fix. None restates the implementation. That each fails on the old build is the implementer's measurement and was not repeated.

**Documentation.** The architecture page, K63, K64, the manifest note and the migration notes match the code. The size, migration-note, path-hygiene and link checks pass. The D4-example check was not re-run, as no D4 example changed in this pass.

**Tests run**, once, after the edits above, on a clean Debug build: 223 passed, 4 skipped, exit code 0, 5 minutes. The skips are the recorded known failure `MaximumRowCount` and three fragments; three more scripts need a SQL Server and were not run.

- Coverage scripts: the implement stage's set (`Orders`, `KeyAffectingUpdate`, `TestSargabilityWithConversion`, `DeferredConstraintsWithKeys`, `Tables`, `DML`), plus the cursor, browse, ordering, session-table, constraint, reference, view and catalog scripts and `Transaction.Atomicity.*`, because the engine's own catalog tables and application transactions go through the changed code.
- Fixtures: `MemoryDeviceConcurrencyTest`, `TableAssignmentEvaluationTest`, `MetadataTagNameTest`, `CursorTest`, `CatalogRollbackSnapshotTest`, `ApplicationTransactionTest`, `AlteredKeyEnforcementTest`, `CopiedKeyEnforcementTest`, `QuotaDeleteCostTest`, `ColumnChangeRollbackTest`, `HeldPlanStalenessTest`, `BufferedOperatorColumnOwnershipTest`, `PartialCommitTest`, `CatalogStoreTest`, `LibraryDropTransactionTest`, and the parser round trip of `Orders.d4`.
