description: When an in-memory table refused a new row because its values collided with a row already there, the refused row could stay behind in one of the table's internal copies. A refused insert now leaves the table exactly as it was, and so does a refused change to the table's definition, which used to lose the rows.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/NativeRowTree.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/tables-in-memory.md, docs/architecture/devices/the-memory-device.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
repro: verified
----
## What was wrong

A table on the in-memory device keeps one tree of rows per order it can be read in. An insert put the row into each tree in turn. Where a tree other than the first refused it (error 104241, which needs a key tagged `DAE.Enforced = "false"` whose promise the application breaks), the trees already written kept the row.

## What was built

- **The insert finds before it writes.** `NativeTable.InternalInsert` finds the row's place in every tree, raising for the first tree that already holds the key, and only then writes to each. This is the design the ticket asked for, not the fallback. The clustered tree is still first, so the same tree is named in the error, and error 117105 is still the inner exception.
- **One insert path in the tree.** `NativeRowTree.InternalInsert` is now the public overload `Insert(manager, rowTreeSearchPath, entryNumber, key, data)`. `Insert(manager, key, data)` and `Update` both call it. Its remarks say what the caller must guarantee; nothing checks it.
- **`PendingInsert`**, a private class in `NativeTable`, holds one tree's rows and position between the two passes. It replaces `IndexInsert`.

## A second defect fixed here

`alter table` can change which key the rows are kept by, and then every tree is rebuilt. `NativeTable.InternalRebuild` dropped the trees and then reinserted the rows one at a time, so a refused row ended the rebuild with the rows gone and the table unreadable. It breaks the same rule through the same insert path, and the fix is local: the new trees are filled first and the old ones dropped afterwards. It is recorded as K65.

## One departure from the ticket

The ticket describes the key and data rows as not owning their values. They now own them until they are written, and then hand them to the tree. The row setter copies every value, so a refused insert frees its own copies, where before they were simply dropped. The update path already works this way. No test covers this: it would show only for a value held as a stream inside a row-valued or list-valued column.

## Measurements

All through an in-process engine, Debug, with no database server, comparing a copy of the build at `e2758402` with the new one.

| Case | Before | After |
|---|---|---|
| The ticket's reproduction, read `order by { B, A }` | `(1,10)(1,20)` | `(1,10)` |
| Refused `alter table T { drop key { A } }` over three rows, then `Count(T)` | *keeps no access path that can be read in order { A asc include nil }* | 3 |
| 24 bulk inserts of 22,500 rows, one tree | 37 s | 36 s |
| 24 bulk inserts of 22,500 rows, three trees | 58 s | 55 s |

The D4 clock counts whole seconds, so the timings are sums of rounded figures. They show no slowdown and do not support a claim that it is faster. The three-tree table was `{ A, B, C : Integer, key { A, B }, order { C }, order { B } }`, filled from a `times` of two 150-row tables and emptied with `delete` after each round. Every one of those deletes succeeded, which needs the trees to agree on every row.

## Tests added

Both are blocks in the coverage script `Orders`:

- `TestUnenforcedInsertTrees`: a refused insert leaves the row in none of the table's orders. Its `DAE.IsClustered` tag makes the refusing tree the second one written; without it the block passes with the defect in place.
- `TestAlterRebuildRefused`: a refused alteration that rebuilds the table keeps its rows and can still be read by its key.

Each was shown to fail on the old build by running the same statements through the command-line tool, not by running `Orders` itself against the old engine.

## Tests run

All passed except the recorded known failure `MaximumRowCount`, which is reported as skipped.

- `Name=Orders|Name=RowInsert|Name=Tables|Name=DML|Name=MaximumRowCount|Name=SystemCatalog|Name=KeyAffectingUpdate|Name=TestSargabilityWithConversion`, with the fixtures `MemoryDeviceConcurrencyTest` and `AlteredKeyEnforcementTest` and the parser round trip of `Orders.d4`: 19 passed, 1 skipped, exit code 0.
- After the last edit, which was to the manifest note: `Orders` again, its parser round trip and `MetadataTagNameTest`: 6 passed.
- The documentation size, migration-note, link, path-hygiene, quoted-source and D4-example checks pass.

Not run: the application transaction, cursor, constraint and `Transaction.*` tests, which also insert into memory tables. They are the natural wider ring for review.

## Known gaps

- The trees are held together against a duplicate key only. Running out of memory part-way through the writes, or a sort operator that raises while a full node is being split, can still leave them disagreeing. A `NOTE:` at `NativeTable.InternalInsert` says so.
- **Rolling back a successful `alter table` can still leave a memory table unreadable.** This was there before and is not fixed here, because it needs the device to take part in undoing a catalog change. Filed as `bug-rolling-back-an-alteration-leaves-a-memory-table-unreadable`. The `NOTE:` on `NativeTable.Reconcile` said this case was harmless; it has been corrected.
- `docs/architecture/devices/the-memory-device.md` is at 1,496 of its 1,500 words, so the next addition to it has to split the page.

## Documentation

Two migration notes on `tables-in-memory.md`, K63 extended with the insert, K65 added, and two sentences on the memory-device architecture page.
