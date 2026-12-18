description: When an in-memory table refused an update because the new values collided with a row already there, the row being changed disappeared. A refused update now leaves the table exactly as it found it, and two smaller faults in the same piece of code were fixed with it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeRowTree.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/tables-in-memory.md, docs/architecture/devices/the-memory-device.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
repro: verified
----
## What was wrong

A table on the in-memory device keeps one tree of rows per order it can be read in. An update that moved a row onto a key another row held, in a key tagged `DAE.Enforced = "false"`, was correctly refused with error 104241, but the tree had already removed the row it was moving, and trees written before the refusing one kept the change. An enforced key never gets this far: its constraint refuses the statement first.

## What was built

**`NativeRowTree.Update` looks before it removes.** New method `ContainsKey(manager, key)`; `Update` calls it before removing the old entry and raises `DuplicateKey` with nothing changed. The later check, after the removal, is gone: it could no longer be reached except with the row already lost.

**`NativeTable.InternalUpdate` asks every tree before it writes any.** New private methods `IsNonClusteredIndexWritten`, `CheckUpdatedKeys` and `CheckUpdatedKey`. The pass runs only where a non-clustered tree will be written, asks the trees in the order they are written (so which tree is named in the error is unchanged), and constructs the inner `IndexException` so that 117105 stays in the chain. The clustered tree is still written last, and a comment says why. `InternalHasRow` now uses `ContainsKey` too.

**Two other defects in the same method, found by probing it and fixed here** under the project rule about local, obvious fixes. Neither needs an unenforced key, so please give them their own look:

- *An update to a value that sorts as equal was lost.* Where the new key compares equal to the old one but holds a different value (`'abc'` to `'ABC'` under `order { Name sort CompareText(left.value, right.value) }`), only the data was replaced and the entry kept its old key. `Update` now stores the new key as well (`RowTreeNode.UpdateKey`), unless the caller passed the same object for both, which is how the data-only calls in `NativeTable` say the key is unchanged. This takes ownership of `newKey` on that path; both `NativeTable` and `NativeMap` already gave it up after the call.
- *A moved row was not reported to open cursors.* Where every column of the table is in its key there is no new data, and that branch removed the entry without raising the row-deleted and rows-moved events. It now goes through `RowTreeNode.RemoveData`, which `DeleteData` shares.

## Measurements, 2026-12-18, Debug, in-process engine, no database server

Before is the build of `c1fd105a`; after is this change.

| Case | Before | After |
|---|---|---|
| `update V1 set { C := 5 } where B = 20; update V1 set { A := 1 } where B = 20;` in one `begin ... end`, error let out | *Exceptions occurred during rollback: ... Internal Index Error: "Key not found."* out of `InternalRollbackTransaction`, on the console and in the log | the 104241 refusal alone, nothing in the log |
| The same two updates in an explicit transaction, then `RollbackTransaction()` | the rollback fails; table holds `(1,10,0)` | the rollback succeeds; table holds `(1,10,0)(2,20,0)` |

`V1` is `{ A : Integer, B : Integer, C : Integer, key { A } tags { DAE.Enforced = "false" } }` holding `(1,10,0)` and `(2,20,0)`. The rollback report needs an earlier change to the lost row in the same transaction: the refused update alone, let out, printed no rollback error before either.

**Cost of the check**, 10,000-row updates, five alternating runs, median milliseconds before then after. `P1` has one tree, `P3` three (`key { A }`, unenforced `key { B }`, `order { C }`).

| Update | Before | After |
|---|---|---|
| one tree, data only | 750 | 787 |
| one tree, key | 2131 | 2148 |
| three trees, data only | 1162 | 1321 |
| three trees, one non-clustered key | 2140 | 2240 |
| three trees, clustering key | 2579 | 2675 |

Single runs of one case varied by up to about 330 ms, so only the three-tree data-only row (about 14 %) is worth reading as a change. It is the case where the pass builds and compares keys and then finds nothing moved.

## Tests

Five blocks in `Orders.d4`, after `TestUnenforcedSessionKey`. Each was run on its own against both builds: each fails before and passes after.

| Block | What it verifies | Failure before |
|---|---|---|
| `TestUnenforcedUpdateRefused` | one tree: the row survives the refusal | *TestUnenforcedUpdateRefused failed.* |
| `TestUnenforcedUpdateTrees` | a tree written before the refusing one is not moved | *... gave (1,10)(1,20), not (1,10)(2,20).* |
| `TestUnenforcedUpdateClustered` | the same where the refusing tree is written first, which rules out reordering as a fix | *... where A = 2 failed.* |
| `TestUpdateWithinTie` | a change only in case is kept | *... where Name = "ABC" failed.* |
| `TestUpdateUnderCursor` | a dynamic cursor does not skip a row | *... 1249, not 12349.* |

`TestUpdateWithinTie` needs its column `N`. The first version had none and passed on the old build, because a read that one index covers never reaches the stale key. The comment in the block says so.

Filters run, all passing with exit code 0:

- `Name=Orders|Name=KeyAffectingUpdate|Name=TestSargabilityWithConversion|Name=DeferredConstraintsWithKeys|Name=Tables|Name=DML|Name~Orders.d4|FullyQualifiedName~MemoryDeviceConcurrencyTest|FullyQualifiedName~TableAssignmentEvaluationTest|FullyQualifiedName~MetadataTagNameTest` (16 cases)
- after a last edit to `Orders.d4` and documentation text only: `Name=Orders|Name~Orders.d4|FullyQualifiedName~MetadataTagNameTest` (6 cases)

The documentation size, migration-note, link and D4-example checks pass.

## Known gaps, and where to look

- **Duplicate keys only.** An update that fails part-way for another reason (a sort operator that raises from D4, memory running out) can still leave the trees disagreeing. This is a tripwire, recorded as a `NOTE:` above `NativeTable.CheckUpdatedKeys`. The old `NOTE:` above `IndexUpdate` is gone.
- **The rollback half has no automated test.** The table above is the by-hand evidence.
- **Insert is not covered**: a refused insert can still leave the row in another tree. That is `bug-a-refused-insert-leaves-a-row-in-another-tree`, next in the queue, which uses `ContainsKey` and extends known-defect row K63.
- **Wider tests worth running here**: the cursor scripts and the catalog fixtures. The catalog's own tables are multi-tree tables in this device, so they go through the new pass, and the cursor-event change affects any dynamic cursor over an all-key table.

## Documentation

Two entries on the *tables in memory* migration page (with `pages.tsv` and the entry count in that tool's README), known defects K63 (this ticket) and K64 (the two extra faults), one paragraph on the memory-device architecture page (1,474 of 1,500 words, so the next addition there will need a split), and the `Orders` note in the coverage manifest.
