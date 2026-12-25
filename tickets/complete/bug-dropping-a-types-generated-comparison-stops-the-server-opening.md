description: Dropping the comparison or equality operator that was generated for an application's own type, which is how one replaces it, left the server unable to start again, and left lists already in use sorted by the old comparison. Both are fixed and reviewed.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Schema/ScalarType.cs, src/engine/DAE/Language.D4/Language.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/GeneratedOperatorDropTest.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs, docs/migration-notes/d4-language/comparing-and-ordering-values.md, tools/docs-migration-notes/pages.tsv
repro: verified
severity: corruption
likelihood: unusual
----
# Dropping a type's generated comparison stops the server opening

## What was wrong

`create type` makes several operators for the new type, and `Plan.AttachDependency` records a use of one of them as a use of the type (or of the representation, property or special value it was made for). A drop of such an operator therefore found nothing that used it. It left behind the type's stored reference to it (error 113239 on the next start), the sorts the engine keeps for the type, and the maps generated for it in SQL devices.

## What changed

- `DropOperatorNode` tells a drop somebody wrote from one the engine makes while altering or dropping the type (`IsOwnerChanging`).
- A drop somebody wrote is refused with error 105171 where the operator is a selector, an accessor or a special value's operator, where a key or an order uses the sort made from it, or where a device has a declared map for it. Otherwise the type's sorts made from the operator go with it, and the type's reference is cleared and stored.
- Generated device maps of the operator go with it, in the engine's own drops too.
- A drop of the type's equality sort no longer acts on the type's declared sort. That mistake had also stopped a type being dropped once `Distinct` had been used over a list of it.
- Five undo classes that were never created are deleted.

`GeneratedOperatorDropTest` has nine cases and `CatalogRollbackSnapshotTest` one more. Three migration notes are on the page *Comparing and ordering values*.

## Review findings

**Checked:** the whole implement diff; every place that creates or compiles a `DropOperatorNode` or a sort drop; every object that can be an operator's generator (type, representation, property and special only, so the owner lookup always has something to find); loading contexts; undo; the new tests; the migration notes. About a dozen scripts were run on the engine before and after the change with `dataphor d4 run --in-process`, a second process standing for the restart.

**Correctness of the fix:** no defect found in it.

- A refused drop of `iCompare`, caught inside a transaction that then commits, leaves the type working after a restart. On the old engine the server did not open.
- The handoff asked whether a failed statement outside a transaction is undone. It is: each call runs in an implicit transaction. Inside an explicit one it is not, and there a refusal by a declared device map can leave the type's sort dropped, which is harmless because the sort is made again at its next use.
- The handoff's unread message, for a special value created on a two-property type whose equality was dropped, is *Unable to resolve operator reference "iCompare"*. The refusal is right, and the type still works after it. On the old engine the type was lost at the restart.

**Fixed here (minor):** the migration note on refused drops recommended `alter type ... { drop representation ... }` without saying that a type's only representation must stay. It also did not say that `alter type` can be refused by a declared map of `IsSpecial`. Both are added.

**Filed (major), both present before this change and measured on both engines:**

- `blocked/bug-a-refused-drop-type-leaves-a-type-that-cannot-be-loaded`: `drop type` drops the type's operators before it checks what uses the type, so a caught refusal leaves a type and tables that cannot be loaded. The same statement deletes a table whose key is on the type, but refuses for one that only has a column of it. The fix stage had measured that deletion and kept it; whether it should stay is a question for the owner.
- `backlog/bug-a-type-can-lose-its-only-representation`: the statement is accepted and the type cannot be loaded or dropped after a restart.

**Tripwires:** none new. The implementer's `NOTE:` on `DropDeviceOperatorMaps` stands: it loads every dependent of the type and starts the devices they are in. That now also applies to `alter type` on a mapped type.

**Tests:** none added or cut. Each case covers one behaviour, and the scripts above found no uncovered defect in the fix.

**Source hygiene, resources, performance:** nothing to change. Encodings and line endings are preserved, the comments give reasons, nothing new holds a resource, and the extra work happens only when a generated operator is dropped.

## What was run

Debug. `dotnet build Dataphor.slnx`: 0 errors. Then `dotnet test tests/DAE.Server.Tests --no-build --filter ...`, once, as four processes side by side. All four exited with 0: 339 passed and 3 skipped (two libraries and one coverage script with recorded failures). Only documentation changed afterwards.

- Libraries: `LibraryRegistrationCorpusTest`, `LibraryLoadingTest`, `LibraryDropTransactionTest`, `LibraryUpgradeOwnerTest`, `LibraryUpgradeRestartTest`
- Corpora, stores, devices: `LibraryAttachTest`, `SamplesCorpusTest`, `CliCatalogCommandTest`, `CliLibraryCommandTest`, `CatalogStoreTest`, `CatalogStoreConcurrencyTest`, and the SQL Server and PostgreSQL translation goldens
- Catalog changes: `GeneratedOperatorDropTest`, `AlteredOperatorTest`, `CatalogRollbackSnapshotTest`, `ConcurrentDDLTest`, `RolledBackDropTest`, `ColumnChangeRollbackTest`, `GrantInOperatorReloadTest`, `OperatorOwnerLosesRightTest`, `LoadedOperatorSourceTest`, `HeldPlanStalenessTest`, `TypeChangeSummaryTest`, `DeviceOperatorMapDefaultClassTest`, `DeviceClassAttributeDropTest`, `DeviceClassAttributeRollbackTest`, `DeferredDeviceStopTest`
- 29 coverage scripts: the `Types*`, `Sorts`, `Orders`, `Operators`, `Operator*Text`, `Library*` (but not `LibraryFilesCoverage`, which holds only comments), `SystemCatalog*` and `Devices` scripts, `SerializationTypes`, `SerializationOperators`, `SerializationDevices`, `ListLibrary`, `TableLibrary`, `ImplicitConversions`, `References`, `EventHandlers`, `SecurityLibrary`, `AggregateOperatorRecompile`

Not run: the live SQL Server and PostgreSQL fixtures, because no server was configured, and Release, which CI covers.

Decided in the ticket and not reopened: a catalog already in this state still fails with 113239 and is rebuilt from its scripts, and a replacement the application declares is not put in the type's reference.
