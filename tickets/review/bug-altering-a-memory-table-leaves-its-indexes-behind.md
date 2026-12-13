description: Adding a uniqueness rule or a sort order to a table kept in Dataphor's own memory, after the table had already been used, left the table without the internal index that addition needs, so reading it in that order stopped with an internal error naming nothing and went on failing until the server was restarted. The alteration now brings the table's indexes back into step with its definition, keeping the rows.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/tables-in-memory.md, docs/architecture/devices/the-memory-device.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
repro: verified
----
## Read this first: the diff spans two commits

An earlier run of this implement stage was killed mid-flight by an API error, after it had written the whole `NativeTable` half and before it had built anything. The runner's salvage commit **b3af7929** ("tess: agent error on … — added resume note") therefore carries 205 lines of this ticket's work in `src/engine/DAE/Runtime.Data/NativeTable.cs`, committed unbuilt and untested. Review the two commits together: `git diff 1c89c16e..HEAD -- src/engine/DAE/Runtime.Data/NativeTable.cs` is the whole of the change to that file.

This run built it, found and fixed a value-ownership defect in it (below), added the device half, the coverage blocks and the documentation.

## What landed

### `NativeTable` - the reconciliation

`NativeTable.Reconcile(IValueManager)` takes the table's own write lock the way `Truncate` does and brings the trees back into step with the table variable, over `AccessPaths` from the prereq ticket:

- where the **first** access path is no longer the clustered tree's key - which an alteration moving the `DAE.IsClustered` tag can do - every tree is rebuilt (`InternalRebuild`): the rows are read out, `InternalDrop`, `Create`, and inserted again, because the clustered tree's key row type and data row type both change with its key;
- otherwise each non-clustered tree whose order the variable no longer derives is dropped, and a tree is built and filled from the rows the table already holds for each derived path that no remaining tree can be read in - the same leading-part rule `Create` builds by, asked of the trees that are left.

An alteration that leaves the derived orders as they were does nothing at all: `Schema.Order.Equals` is by value, so a re-derivation of the same orders matches the keys of the trees already built.

Three helpers came with it, two of them shared with code that already existed, which is most of the 205-line figure above: `NewNonClusteredIndex` (the one place a non-clustered tree is built, so that `Reconcile` builds the tree `Create` would have), `InternalIndexFor` (`IndexFor` without the lock, for a caller holding it), and `ForEachRow` (each row of the table read out of the clustered tree's own chain of data nodes, rather than through a `Scan`, which would take the read lock inside the write lock the two callers hold - the lock refuses to recurse).

`CurrentIndex` - the lookup a scan makes to follow a tree a `Truncate` replaced - now goes through the named lookup rather than indexing the list, because a `Reconcile` can **drop** a tree rather than replace it. A cursor left open across an alteration that drops its order therefore fails with *Table "…" keeps no access path that can be read in …* (the error the prereq added) instead of an array-bounds error.

**The ownership defect fixed in this run.** `ForEachRow` as committed set `row.ValuesOwned = false` on the row it handed the callback, with a comment saying the values belong to the tree. They do not: `Row.CopyTo` goes through the indexer setter, which copies every value (`DataValue.CopyNative`) whoever owns the source, so the row held copies of its own and `ValuesOwned = false` meant `Dispose` never freed them. For a column of a native scalar type `CopyNative` returns the value itself and nothing leaks, which is why the coverage script would never have shown it; for a column whose values are held out of line (a `Binary` or `Graphic` kept as a stream) each row read leaked a stream for the life of the server process. The flag is gone - the row owns its copies and disposes them - and the comments on `ForEachRow` and `InternalRebuild` now say which way the values actually travel.

### `MemoryDevice` - calling it

`InternalExecute`'s `AlterTableNode` arm (the `// TODO: Memory device alter table support` is gone) finds the native table the way the `DropTableNode` arm does - `GetTables(tableVar.Scope)` under that list's lock, then `IndexOf(tableVar)` - and reconciles it, doing nothing where the table has not been touched yet, since the `NativeTable` built when it first is will be built from the altered variable.

`InternalPrepare` is unchanged: it still refuses an alteration that creates or drops a **column** on a memory table, and the engine refuses a column type change for every device (`AlterTableVarNode.AlterColumns`), which together are why `Reconcile` can leave `TableType` and `RowType` alone outside the rebuild.

## Where to point a reviewer

Things this run decided that are worth a second opinion, in the order I would look at them:

- **The reconciliation is asked for on every one of the three device calls an `alter table` makes.** `AlterTableNode.InternalExecute` calls the device once per group - columns, then dropped keys and orders, then created ones - and **only the last of those comes after the catalog carries both the drops and the creates**: the drop group reaches the device *before* `DropKeys`/`DropOrders` are applied to the table variable, so reconciling there would see nothing. Rather than gate on what a group carries, every call reconciles; the earlier two derive the orders, find them unchanged and return. The cost of a no-op pass is one `AccessPaths` derivation, which draws a few catalog object identifiers (see its own remarks on that). Gating it on the created-keys-and-orders group instead would be wrong - a pure `drop order` carries nothing there - and gating on "either group non-empty" would be a second place that has to know the call order. The comment at the site states this.
- **A rolled-back alteration keeps the trees the reconciliation built.** The memory device's own rollback is a no-op (the engine's undo log drives it; see the accepted-tradeoff `NOTE:` in `MemoryDeviceSession`), so a tree built for an order the rollback took away is maintained on every write and read by nothing. Waste, never a wrong answer - the dropped-order case. Recorded as a `NOTE:` at `Reconcile` rather than as a ticket, per the ticket's instruction.
- **`DAE.IsClustered` moved by an alteration** reaches the rebuild arm through `create order`/`create key` with the tag, and through `alter key`/`alter order`, all of which the catalog applies before the last device call. The one route that would miss is the table variable's own metadata, applied after the last device call - but the tag is read from a key's or an order's metadata (`Compiler.FindClusteringOrder`), never the table's, so there is nothing there to miss. Worth checking that reading.
- **`InternalRebuild` copies each row twice** - `ForEachRow` hands out a row holding copies, and the rebuild copies that again because the row is disposed when the callback returns. It runs only where the clustering order itself moved. Left as it is for clarity; say so if you would rather it moved the values.
- **An open scan across a reconciliation** follows its tree through `CurrentIndex` under the read lock, so it either moves to the new tree or raises the named error; a tree whose nodes were deallocated is not reachable through it. That is exactly the shape `Truncate` already had, not something this adds.
- **A process-scoped memory table** (`Storage.Scope = "Process"`) is reconciled in the device session that executes the alteration, which is the only session holding it. Same reach as the `DropTableNode` arm.

## Tests

Four blocks appended to `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4` (the script that already owns the access paths an in-memory table keeps), each on a table holding three rows **before** the alteration, with every read compiled after it - `CheckSupported`, `TestSearchable` and `CheckCount` each compile the expression they are handed, which is what it takes to reach this at all:

| Block | What it pins |
|---|---|
| `TestAlterCreateOrder` | the reproduction: `create order { B }` on a used table, then the rows, the access path and the sequence against the engine's own answer (`browse by`) - plus an insert *after* the alteration, read again, so the new tree is shown to be maintained and not merely filled once |
| `TestAlterCreateKey` | the same through `create key { B }` - a key is an access path as a declared order is, and reaches the device through the same node |
| `TestAlterCreateClusteredOrder` | the rebuild arm: `create order { B } tags { DAE.IsClustered = "true" }` changes the first access path, so every tree is rebuilt; the rows, a restriction by the table's own key (the rebuilt clustered tree answering), the access path and the sequence |
| `TestAlterDropOrder` | the mirror, and the half this could get wrong by dropping a tree the table is still read through: `drop order { B }` and then an ordered read, which the engine sorts for now. **No `CheckSupported`** - the device is no longer expected to offer that path |

**Proved to fail without the fix**, by replacing the `Reconcile` call in the device arm with an empty statement, rebuilding and running `--filter Name=Orders`: 1 of 1 run failed at the first new block with *Table "General.TestAlterCreateOrder" keeps no access path that can be read in order { B asc, A asc }*. The call was restored and the suite re-run. Note what that message says about the ticket's own description: the unnamed *Index was outside the bounds of the array* it quotes is what the code did **before the prereq landed**; with the prereq and without this fix, the failure is already named. This ticket removes it.

`coverage-manifest.json`'s `Orders` note gained this defect's paragraph and a sentence on why one block has no `CheckSupported`.

### What was run

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Tables|Name=SessionTables|Name=LibraryAdministration"
```

Build clean (0 errors; the 203 warnings are the tree's own). The filter is the ticket's: `Orders` is the script this changes, `Tables` and `SessionTables` are the scripts that alter tables, `LibraryAdministration` alters catalog-held ones. **Passed: 5 of 5, 17 s**, on the final state of the tree. No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

Review's wider ring: the other `DAE.Server.Tests` fixtures around the memory device and the engine areas this touches - the coverage scripts for tables, cursors, DML and orders, and the in-process engine fixtures - rather than the part commands; nothing here goes near the build or test infrastructure, the lexer, the parser or the compiler.

## Documentation

- **K59** in `docs/modernization-plan/known-defects.md`, after K58, with the 2026-12-13 measurement, the reason a read compiled before the alteration does not reach it, and the error the coverage script fails with when the reconciliation is disabled.
- A migration-notes entry on `docs/migration-notes/d4-language/tables-in-memory.md` - the child page the prereq cut, 962 words then and **1,215 now**, so the 4,000-word gate is not in play here; the parent `d4-language.md` was not touched and stands at 3,550. `Look for`: `` `alter table`, `create key`, `create order`, `System.Temp` ``. Its `pages.tsv` line is added (key `125de586df46`).
- One paragraph on `docs/architecture/devices/the-memory-device.md`, in *One derivation, and the leading-part rule*, saying when the trees are derived and what an alteration does about it; "derived once" in the sentence above it became "derived in one place", which is what it meant. Page **1,351 of 1,500 words** - the next architecture text about the memory device has little room.
- `python tools/docs-size-check/check_size.py` (62 files, 0 over), `python tools/docs-migration-notes/check_notes.py` (341 entries, 33 pages, 0 errors), `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` (4,297 links, 0 errors) all pass.

## Not done, and not filed

- No ticket was filed; nothing here needed one. The site-claim grep over `tickets/backlog tickets/fix tickets/plan tickets/implement tickets/review` for `MemoryDevice.cs` and `NativeTable.cs` returns three open backlog tickets, and none of them is a home for anything found here: `bug-a-clustering-key-may-be-one-two-rows-can-share` is a different site (the compiler's answer to which key a table's rows are kept in, for an unenforced or sparse key), `debt-memory-device-transaction-isolation` is the rollback tradeoff this one's `NOTE:` leans on, and `debt-check-tag-names-in-the-other-tag-namespaces` is about tag spelling.
- The one concern that could have been a ticket - a rolled-back alteration leaving a tree behind - is conditional and parked as a `NOTE:` at `NativeTable.Reconcile`, per this ticket's own instruction.
