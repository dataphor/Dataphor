description: An operator stored in the catalog could start calling a different operator, or reading a different table, depending on who called it - which library they were working in, or whether they had a session table of the same name. It now always means what it meant when it was written.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/Server/ServerProcess.cs, tests/DAE.Server.Tests/StoredObjectNamesTest.cs, docs/migration-notes/d4-language.md
difficulty: medium
repro: verified
----
# A stored object is compiled with its own names, not its caller's

## What was built

`Plan` has a new pair, `PushStoredObjectContext(library)` and `PopStoredObjectContext()`. While one is pushed, `CurrentLibrary`, `NameResolutionPath` and `DefaultDeviceName` answer from the given library (or the session's, where it is null), and `SessionObjects` and `SessionOperators` are empty. The session itself is not changed, because its processes share its current library. The doc comment on the method states the rule and why.

As the ticket designed it, the context is pushed:

- in the new `Compiler.CompileOperatorDefinition`, which `RecompileOperator`, `RecompileAggregateOperator` and `CompileAlteredOperator` all call. It pushes nothing for a session operator or an application transaction's copy.
- in `ServerCatalogDeviceSession.LoadPersistentObject`, with null, because the loading context has already set the library.
- in `ApplicationTransactionDevice.AddOperator`, unless the operator is a session operator. A session operator has no library, which used to be a null reference there; its loading context now gets an empty library name.

`ServerProcess.PushLoadingContext` makes its refusal check before it changes anything. It has no test, as the ticket says.

## What was added to the design, and why

The ticket's application transaction case started from an empty stored table. With rows in it, and a commit, the design as written still gave wrong answers. Measured with a stored table of 3 rows, a session table of the same name with 2, and an operator that inserts one row and counts:

| | Operator answers | Stored table after commit | Session table after commit |
|---|---|---|---|
| no session table (correct) | 4 | 4 | - |
| HEAD | 3 | 3 | 3 |
| the design as written | 1 | 3 | **3: the commit wrote to it** |
| now | 4 | 4 | 2 |

An application transaction works on copies of the tables, and the engine writes its own statements to make a copy, fill it and commit it. Those were compiled with the caller's names too. The copy belongs to the device, not the session, so a wrong one would serve later callers as well (read in the code, not measured). The context is now also pushed in:

- `CopyTableVar`, unless the table is a session table: the copy's definition, and its defaults and event handlers. The defaults are compiled when the `alter table` executes, in the program's own plan, so the context is pushed on that plan too.
- `CompileTableMapRetrieveNodes`, which the commit writes through.
- `EnsureOperator`, which finds the operator of an event handler.
- `BaseTableVarNode.EnsureJoinATNode` (`TableNodes.cs`), which copies rows in from the stored table.

The last three push it for a session table too. Their statements name every object by its catalog name, which for a session table is a generated one.

Before this, inside an application transaction, a session operator of the same name also replaced the operator in a stored table's column default (99 where the stored one gives 7), and one with the name of a `before insert` handler's operator made the insert fail with a null reference.

## Tests

`tests/DAE.Server.Tests/StoredObjectNamesTest.cs`, 9 cases. Run against the HEAD engine, 8 fail; the ninth is marked below.

| Test | Verifies |
|---|---|
| `ARightsChangeLeavesAnOperatorCallingItsOwnLibrary` (two cases) | After a rights change, an ordinary and an aggregate operator called from the other library, in each direction |
| `AnAlterFromAnotherLibraryBindsTheBodyInTheOperatorsOwn` | An alter run from the other library, in both directions, before and after a restart |
| `AStoredOperatorIsCompiledAgainWithTheStoredTable` | A rights change and an alter, for a caller with a session table of the name |
| `ASessionOperatorIsCompiledAgainWithTheSessionsTable` | A session operator still sees the session's table. Passes at HEAD: it guards the branch that pushes nothing |
| `AStoredOperatorIsLoadedWithTheStoredTable` | The first load after a restart, in a session with a session table of the name |
| `AnApplicationTransactionChangesTheStoredTable` | The table above: the operator's answer, the stored table and the session table after the commit |
| `AnApplicationTransactionCopyOfATableUsesStoredOperators` | The default and the `before insert` handler of a stored table, with session operators of the same names |
| `ASessionOperatorCanChangeDataInAnApplicationTransaction` | The null reference |

## What was run

`dotnet build Dataphor.slnx` has no errors. All of these passed in Debug, with exit code 0. After them, only a doc comment in `Plan.cs` and the documentation changed.

- `StoredObjectNamesTest`, `AlteredOperatorTest`, `LoadedOperatorSourceTest`, `OperatorOwnerLosesRightTest`, `GrantInOperatorReloadTest`, `SchemaCacheInvalidationTest` (40)
- `ApplicationTransactionTest`, `CatalogRollbackSnapshotTest`, `PreparedPlanRecompileTest` (110), and `RemoteEventHandlerCacheTest` (4)
- coverage scripts `AggregateOperatorRecompile`, `Operators`, `Views`, `SystemCatalogOperators`, `ApplicationTransactions`, `SessionTables`, `SessionAndProcessScopedTables`, `RemoteATOperatorEvaluation`, `EventHandlers`, `LibraryUpgrades`
- `check_notes.py` and `check_size.py`, both clean

## Known gaps

- **A running operator still reads the caller's session table through a browse cursor**, and an updateable cursor's concurrency check fails for the same reason. Those statements are compiled while the operator runs, and the context cannot simply be pushed there. Filed with measurements as `bug-a-running-operator-reads-the-callers-session-table` (backlog).
- A view expanded into the caller's query is still `bug-a-view-reads-the-callers-session-table` (backlog), as planned.
- `ApplicationTransactionDevice.ResolveSourceOperator` also looks an operator up by its catalog name in the caller's plan. `ServerProcess` uses it for the dependencies it reports to a client. A session operator of that name could answer; read in the code, not tried, not changed.
- No test covers an application transaction's copy of a view, or of a table in a library other than the caller's. A direct insert into a table of the other library, inside an application transaction, was tried by hand and worked before and after.
- `docs/migration-notes/d4-language.md` is at 3,897 of its 4,000 words, so the next entry there will probably need a child page.
