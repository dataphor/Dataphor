description: An operator stored in the catalog could start calling a different operator, or reading a different table, depending on who called it - which library they were working in, or whether they had a session table of the same name. It now always means what it meant when it was written.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/Server/ServerProcess.cs, tests/DAE.Server.Tests/StoredObjectNamesTest.cs, docs/migration-notes/d4-language.md
difficulty: medium
repro: verified
----
# A stored object is compiled with its own names, not its caller's

## The defect

The engine compiles a stored object's text again after its owner's rights change, when it is altered, when it is first loaded after a restart, and when an application transaction makes its own copy. Each time the names were looked up in the caller's current library, and among the caller's session tables and operators first.

## How it works now

`Plan.PushStoredObjectContext(library)` says that a stored object is being compiled. While it is pushed, the plan answers from that library (or the session's, where it is null) and the session has no objects. It is pushed:

- for a recompile and an alter (`Compiler.CompileOperatorDefinition`), but not for a session operator or an application transaction's copy;
- for a load from the catalog store (`ServerCatalogDeviceSession.LoadPersistentObject`);
- for the copies an application transaction makes of operators and tables, and for the statements that fill and commit those copies (`ApplicationTransactionDevice`, `BaseTableVarNode.EnsureJoinATNode`);
- for the select that finds a base table's row for a concurrency check (`TableNode.CompileSelectNode`), unless it is a session table.

A session operator that changes data can now be called inside an application transaction; it used to fail with a null reference. `ServerProcess.PushLoadingContext` makes its refusal check before it changes anything.

## Limits that remain

- A stored operator that reads through a browse cursor still reads the caller's session table: `bug-a-running-operator-reads-the-callers-session-table` (backlog).
- So does a view expanded into the caller's query: `bug-a-view-reads-the-callers-session-table` (backlog).

## Review findings

**Fixed in this pass**

- **An application transaction that updated a stored table still failed at commit when the caller had a session table of that name.** The handoff's commit case only inserted. Before changing a row the commit selects it, and that select was compiled with the caller's names: "Optimistic concurrency check failed". The select is kept on a node every session shares, so the damage lasted: after one such commit, an update of the same table went on failing once the session table was dropped. Both were measured. `TableNode.CompileSelectNode` now pushes the context for a base table that is not a session table. `AnApplicationTransactionChangesTheStoredTable` now updates a row as well; it failed before the fix. The same change cured the updateable cursor recorded in `bug-a-running-operator-reads-the-callers-session-table`, and that ticket is narrowed to match.

**Filed:** nothing new. One line was added to `bug-a-view-reads-the-callers-session-table` about `ResolveSourceOperator`, the lookup the handoff left open. It cannot go wrong today, because a session operator of the name would already have been chosen when the caller's statement was compiled. It could once views stop seeing session operators.

**Checked, nothing found**

- *Every place that makes a `Plan` or reads the session's library and objects directly.* Apart from the two backlog tickets, those that remain compile the caller's own statement or the engine's own drop and check-table statements.
- *Generated operators, which have no library.* `create operator` marks only session operators and application transaction copies as generated, and `CompileOperatorDefinition` leaves both out.
- *`EnsureJoinATNode` passes null, so it compares keys using the session's library.* Suspected of failing for a key type from a library the caller cannot see. Tried with a type in one library and a caller in the library it requires: the right result.
- *By hand, with `dataphor d4 run --in-process`, in an application transaction with a session table of the name:* update, delete and insert, directly and (insert and delete) through a view. The stored and session tables were right each time.
- *Resource cleanup.* The plans on which the context is pushed and never popped are local to one method.
- *Tests.* All nine cases check behaviour through D4, and none was cut.
- *Documentation.* The migration note matches the behaviour. The developer's guide does not say which library an altered body uses, so nothing there was wrong. `check_notes.py` and `check_size.py` are clean.

**Tripwires:** none. Nothing found was a concern that only matters later, apart from the line added to the view ticket.

## What was run

`dotnet build Dataphor.slnx`, no errors. Then one ring wider than the implement stage, once, in Debug, after the fix; every run ended with exit code 0:

- 57 passed: `StoredObjectNamesTest`, `AlteredOperatorTest`, `LoadedOperatorSourceTest`, `OperatorOwnerLosesRightTest`, `GrantInOperatorReloadTest`, `SchemaCacheInvalidationTest`, `OperatorCharacteristicTagTest`, `PreparedPlanRecompileTest`, `RemoteEventHandlerCacheTest`, `CursorTest`, `ViewTagPrecedenceTest`, `LibraryUpgradeRestartTest`.
- 155 passed: `ApplicationTransactionTest`, `CatalogRollbackSnapshotTest`, `TransactionBeginTest`, `ConcurrentDDLTest`, `LostTransactionTest`, `RemoteValidateTest`, `LibraryLoadingTest`, `BufferedOperatorColumnOwnershipTest`.
- 29 of 32 coverage scripts passed, for operators, views, application transactions, session tables, event handlers, cursors, browse, serialization, the system catalog, libraries and transactions. The runner reported the other three as skipped, not failed: `Transaction.Atomicity.Run`, `Transaction.Isolation.Run` and `ViewDependencies`.
