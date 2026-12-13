description: Adding a uniqueness rule or a sort order to a table kept in Dataphor's own memory, after the table had already been used, left the table without the internal index that addition needs, so reading it in that order stopped with an internal error naming nothing and went on failing until the server was restarted. The alteration now brings the table's indexes back into step with its definition, keeping the rows.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/tables-in-memory.md, docs/architecture/devices/the-memory-device.md, tools/docs-migration-notes/pages.tsv
----
## What landed

A table on the in-memory device keeps one internal index - a tree - per order it can be read in, and those trees are derived from the table variable when the table is first touched. Nothing re-derived them afterwards, so an `alter table` that added a key or a declared order changed what the device offered while the table kept what it had, and a read in the added order failed with *Index was outside the bounds of the array* for the life of the server process. `NativeTable.Reconcile` now brings the trees back into step with the variable, keeping the rows, and the memory device's `alter table` arm calls it. **K59** in `docs/modernization-plan/known-defects.md` is the defect's record.

The change spans two commits, because an earlier run of the implement stage was killed mid-flight: the runner's salvage commit **b3af7929** carries the whole of the `NativeTable` half, committed unbuilt, and `ticket(implement): bug-altering-a-memory-table-leaves-its-indexes-behind` carries the device half, the coverage blocks and the documentation.

Three branches, all in `NativeTable.InternalReconcile`, under the table's own write lock:

- where the **first** access path is no longer the clustered tree's key - which moving the `DAE.IsClustered` tag can do - every tree is rebuilt from the rows the table holds, because the clustered tree's key row type and data row type both change with its key;
- otherwise each non-clustered tree whose order the variable no longer derives is dropped;
- and a tree is built and filled from the rows the table already holds for each derived order that no remaining tree can be read in - the same leading-part rule `Create` builds by, asked of the trees that are left.

An alteration that leaves the derived orders as they were does nothing at all.

## Review findings

### What was checked

The diff was read first, before the handoff, across both commits. Beyond reading, these claims were checked against the code they depend on, and the ones that needed running were run:

- **The call-ordering argument at the device arm**, against `AlterTableNode.InternalExecute`: confirmed. The device is called once per group of alterations; the drop group reaches it *before* `DropKeys`/`DropOrders` are applied to the table variable, so only the third call sees both the drops and the creates. Reconciling on all three rather than gating on what a group carries is the right call, and a bare `drop order` confirms it - that statement carries nothing in the created group.
- **The claim that columns cannot have moved**, which is what lets `Reconcile` leave the row types alone outside the rebuild: confirmed at both sites. `MemoryDevice.InternalPrepare` refuses a column create or drop on this device, and `AlterTableVarNode.AlterColumns` refuses a column type change for every device.
- **That a no-op pass really is a no-op**: `Schema.Order.Equals` compares counts and then `OrderColumn.Equivalent`, which compares column name, direction and `Sort.Equivalent`, which compares the compare expression's text. All by value, so a re-derivation of the same orders matches the keys of the trees already built.
- **`ForEachRow`'s walk** of the clustered tree's chain of data nodes, and its cast to the data-node type: sound. Only data nodes are threaded into that chain (`NativeRowTree.InternalInsert` sets the links for the data node type alone), a split's new root is a routing node and does not touch `Head`, and `Head` is otherwise written only at construction and in `Drop`.
- **Whether the drop loop can take away a tree a surviving access path still needs**: it can, and the build loop that follows puts one back, because `IsKept` is asked of the trees that are left. Exact equality in the drop loop against the leading-part rule in the build loop is the right pairing, and the resulting set serves every derived order.
- **Filling a tree for a newly created key, over rows that might violate it**: `AlterTableVarNode.CreateKeys` validates the key over the table before the key reaches the catalog and so before the device's third call, so a table with duplicates fails validation rather than reaching a duplicate-key error from inside the tree.
- **Lock ordering**: `Reconcile` takes the table's write lock inside `lock (tables)`, which is the order the `DropTableNode` arm and `EnsureNativeTable` already take them in; nothing takes them the other way round.
- **Error paths**: an `AccessPaths` that raises leaves the table untouched, and a failure part-way through the rebuild leaves the row count equal to the rows actually present and disposes every row it had read out.
- **Source hygiene**: CRLF throughout, no byte-order mark added, tabs, nothing over-long. `git diff --check` flags all 400 added lines, which is the CR of a CRLF file and is how every file in this tree reads.
- **Documentation**, treated as out of date until read: the four changed pages, plus `docs/developers-guide/devices.md` and a search for any surviving statement that an `alter table` is unsupported on this device. None left, and the `// TODO: Memory device alter table support` is gone from the source. `python tools/docs-size-check/check_size.py` passes (62 files, 0 over).

### Found and filed

**A table whose rows are private to a session or a connection is only brought into step for whoever ran the alteration.** A table variable tagged `Storage.Scope = "Session"` or `"Process"` has one native table per session or per connection, while the variable itself is one catalog object any of them can alter - so the reconciliation reaches exactly one copy and every other goes on keeping the trees it was built with. Measured 2026-12-13 through an in-process engine over two connections of one session, each holding a row of a table tagged `Storage.Scope = "Process"`: the connection that ran `alter table TP { create order { B } }` then read in that order without trouble, and the other failed with *Table "General.TP" keeps no access path that can be read in order { B asc, A asc }*. This is **not** a regression - before this ticket every copy was stale, including the altering one - and closing it needs the device to be able to find a table variable's private copies across connections, which it has no way to do today, so it is a structural decision rather than a correction at the call site. The `DropTableNode` arm reaches no further and leaves the other copies' rows behind in the same way. Filed as `bug-altering-a-memory-table-reaches-one-process` in `backlog/` (contrived likelihood: nothing in `libraries/`, `samples/` or `tests/` declares the tag except the one coverage script that demonstrates the privacy, and that script never alters such a table), with a `NOTE:` at the device arm pointing at it.

### Found and corrected inline

**One claim in the handoff is wrong, and the code it describes is right.** The implement run removed `row.ValuesOwned = false` from `ForEachRow`, which is correct - `CopyTo` goes through the indexer setter, which copies whoever owns the source, so the row owns its copies and must free them. But its stated consequence - "for a column whose values are held out of line (a `Binary` or `Graphic` kept as a stream) each row read leaked a stream for the life of the server process" - does not hold, and was measured not to. With the flag put back and the engine rebuilt, three rows carrying a four-byte and then a 21,600-byte `Binary`, altered both ways, left `Diagnostics.StreamCount()` reading **0** before the alteration, 0 after, and 0 with the rows still in the table: a stream-backed value stored in a memory-table *column* is not held as a stream identifier, so `DataValue.CopyNative` takes its byte-array branch and nothing reaches the stream manager. What the flag actually cost was one managed copy per row that the garbage collector reclaims. The removal stands; its consequence was overstated, and neither K59 nor the migration note repeats the claim, so nothing tracked needed editing.

A coverage block written to pin that leak was **cut** before it landed, for the same reason: it asserted a stream count that does not move either way, which is a test that verifies nothing.

### Added

**One block, `TestAlterRowValuedColumn`, for a contract the four implement-stage blocks leave unverified.** All four carry only columns the engine holds as plain values, which a row hands out of itself as the thing stored; a row-valued column is handed out as a value object instead, so reading one out of the table and putting it back travels a different branch of the copy. `ForEachRow` is new code and that branch is reached only through it, so all four blocks would pass with it broken. The block runs both arms over a table with a row-valued column and checks the column's contents afterwards. It is a characterization of that path, not a reproduction: nothing was found wrong in it, and the block was not shown to fail against a deliberately broken copy. The rebuild arm's reach was confirmed rather than assumed - a temporary throw in `InternalRebuild` showed that the block's first alteration takes the populate arm only and its second reaches the rebuild - and the throw was removed before the final build.

### Tests cut: none

Each of the four implement-stage blocks lands somewhere distinct, so none restates another: `TestAlterCreateOrder` is the reproduction and the one proved to fail without the fix, `TestAlterCreateKey` reaches the device through a different catalog arm and leaves a tree with a different key (a non-sparse enforced key is its own access path, uncompleted), `TestAlterCreateClusteredOrder` is the only one on the rebuild branch, and `TestAlterDropOrder` the only one on the drop branch. None mocks anything the repository owns.

### Considered and declined

- **The rebuild copies each row twice**, which the handoff asks for an opinion on. Left as it is. A copy is unavoidable - the rows have to survive the drop of the trees they were read from - and the second is the price of `ForEachRow`'s contract that the row it hands out is disposed when the call returns. The arm runs only where the clustering order itself moved, which needs the `DAE.IsClustered` tag that no shipped library or sample carries.
- **An open scan whose tree a reconciliation drops.** The handoff is right that this is the shape `Truncate` already had: `CurrentIndex` now raises an error naming the table and the order where it used to index an array with -1, and a scan repositions through it. A scan sitting mid-table does not reposition on `Next()` and so still reads a tree whose nodes were deallocated - which is `Truncate`'s existing behaviour, documented at `FollowTruncate`, and not something this adds.
- **Three `AccessPaths` derivations per `alter table`** on every memory table, two of them finding nothing to do. The alternative is a second place that has to know the device call order, which is worse; the comment at the site states the trade.
- **The accepted-tradeoff `NOTE:` in `MemoryDeviceSession`** about the device's no-op rollback, which `Reconcile`'s own tripwire leans on, was left alone: its revisit condition (`debt-memory-device-transaction-isolation` being taken up) has not tripped.

### Tripwires

- The implement run's `NOTE:` at `Reconcile` - a rolled-back alteration keeps the trees the reconciliation built, because the device's own rollback is a no-op - is correct and stays where it is, per this ticket's instruction to park it rather than file it.
- New `NOTE:` at the device's `alter table` arm for the per-session and per-connection reach, naming the measurement and the ticket it was filed as.

### What was run

One ring wider than the implement stage's four scripts, run once as a single `dotnet test tests/DAE.Server.Tests --no-build --filter` over a fresh `dotnet build Dataphor.slnx`: the implement set (`Orders`, `Tables`, `SessionTables`, `LibraryAdministration`) together with the neighbouring coverage scripts a regression in this would show up in - `SessionAndProcessScopedTables`, `TableIndexer`, `TableLibrary`, `ScanTable`, `Cursors`, `CursorLibrary`, `Browse`, `DML`, `KeyAffectingUpdate`, `RowInsert`, `Sorts`, `Devices`, `MaximumRowCount`, `Constraints`, `NodeOptimization`, `PlanCache` - and the eight fixtures around the memory device and catalog DDL (`MemoryDeviceConcurrencyTest`, `ConcurrentDDLTest`, `ColumnChangeRollbackTest`, `CatalogRollbackSnapshotTest`, `SchemaCacheInvalidationTest`, `PreparedPlanRecompileTest`, `QuotaDeleteCostTest`, `TableAssignmentEvaluationTest`). **149 passed, 0 failed, 1 skipped** (`MaximumRowCount`, which needs a database server), 2 m 40 s. The part commands were not run: nothing here goes near the build or test infrastructure, the lexer, the parser or the compiler.

After the review's own edits, only what covers them was re-run, as the stage rules ask: `Name=Orders|Name=SessionAndProcessScopedTables|Name=SessionTables|Name=Tables|FullyQualifiedName~CoverageManifest` - 5 passed, 17 s - and `Name=Orders` once more after the last edit to that script. Builds clean throughout (0 errors; the warnings are the tree's own). No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

The measurements in this review were taken with `dataphor d4 run --in-process` over a copy of the runtime layout's library folder, which is how both the overstated-leak question and the private-copy question above were settled.
