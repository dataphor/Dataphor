description: An operator stored in the catalog can start calling a different operator, or reading a different table, depending on who calls it - which library they are working in, or whether they have a session table of the same name. It should always mean what it meant when it was written.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/Server/ServerProcess.cs, tests/DAE.Server.Tests/AlteredOperatorTest.cs, tests/DAE.Server.Tests/StoredObjectNamesTest.cs, docs/migration-notes/d4-language.md
difficulty: medium
repro: verified
----
# A stored object is compiled with its own names, not its caller's

## The defect

The engine compiles a stored object's text again at four moments: when a change of its owner's rights has marked an operator, when `alter operator` replaces a body, when an operator that changes data is first called inside an application transaction (the engine then compiles a copy of it that works on the transaction's own tables), and when an object is first read back from the catalog store. Each time, `Plan` answers every question about names from the *session* that happens to be running: `CurrentLibrary` and `NameResolutionPath` come from the session's current library, and `SessionObjects` and `SessionOperators` are that session's own tables and operators, which are searched before the catalog.

A stored object may never refer to a session object (`Plan.AttachDependency` refuses it, and the Developer's Guide says so), and its unqualified names belong to its own library. So neither of the session's answers is ever right for one.

Measured 2026-12-24 with `dataphor d4 run --in-process`, on a library `PLow` and a library `PHigh` that requires it, each with an operator `PName()` that returns its library's name:

| What compiles the text | Caller | Today | With the prototype below |
|---|---|---|---|
| recompile after a rights change, operator in `PHigh` | working in `PLow` | silently calls `PLow.PName`, for every later caller too | calls its own |
| the same, operator in `PLow` | working in `PHigh` | "cannot reference object ... because the referenced library is not required" | works |
| both of the above for an aggregate operator | the same | the same two results | works |
| recompile while another object is being loaded, `PHigh.PName` already in memory | - | the same error | works |
| recompile, or `alter operator`, of an operator that reads table `QTab` | has a session table `QTab` | "cannot reference object ... because it is not contained within a library" | reads the stored table |
| `alter operator PHigh.X() begin result := PName(); end` | working in `PLow` | silently calls `PLow.PName`, and still does after a restart | calls its own |
| `alter` of a `PLow` operator | working in `PHigh` | refused | works |
| first load of a stored operator or table after a restart, no rights change at all | has a session table or session operator of a name its text uses | "Errors occurred while attempting to deserialize catalog object" | works |
| first call in an application transaction of an operator that inserts into `QTab` and counts it | has a session table `QTab` with 2 rows; the stored one is empty | **answers 3: it wrote to and read the caller's session table** | answers 1 |
| first call in an application transaction of a *session* operator that changes data | - | "Object reference not set to an instance of an object" | answers 1 |

The last row is a second fault at the same line: `ApplicationTransaction.AddOperator` reads `operatorValue.Library.Name`, and a session operator has no library.

## The design

`Plan` gets a context, pushed and popped like its others, that says "what is being compiled is the definition of a stored object":

```csharp
/// The library is the object's own, or null to go on using the session's.
public void PushStoredObjectContext(Schema.LoadedLibrary library)
public void PopStoredObjectContext()
```

While one is pushed:

- `CurrentLibrary` is the given library, or the session's where it is null.
- `NameResolutionPath` is `CurrentLibrary.GetNameResolutionPath(<server>.SystemLibrary)`, and `DefaultDeviceName` uses `CurrentLibrary`. Both ask the session directly today.
- `SessionObjects` and `SessionOperators` are empty.

Everything in the compiler already asks the plan for these, so nothing else has to change. Keep it on the plan and do not switch `ServerSession.CurrentLibrary`: every process of a session shares that property. That also settles the ticket's question about `PushLoadingContext`, which refuses a non-loading context inside a real loading context: the plan's context does not go through it, so a recompile during a load is fine.

Where it is pushed:

- **Recompile and alter, written once.** A new private `Compiler.CompileOperatorDefinition(Plan, Schema.Operator)` pushes the context with `operatorValue.Library`, calls `CompileOperatorBody` or `CompileAggregateOperatorBlocks` by the operator's type, and pops it. `RecompileOperator`, `RecompileAggregateOperator` and both branches of `CompileAlteredOperator` call it. It pushes nothing for a session operator, which has to see session names (`IsSessionObject`), or for an application transaction's copy (`IsATObject`), which has no library and is not reached by a recompile today, because it is only created inside an application transaction and so is never marked.
- **Load.** `ServerCatalogDeviceSession.LoadPersistentObject`, around `Compiler.Compile`, with null: the loading context has already set the session's library there.
- **Application transaction.** `ApplicationTransaction.AddOperator`, around `Compiler.Compile`, with `operatorValue.Library`, unless the operator is a session operator. Pass `String.Empty` to its `LoadingContext` when the operator has no library; that is the value the context already takes to mean "leave the library alone".

This was built in a copy of the source outside the tree and gave the last column of the table; a session operator that reads a session table still worked, before and after an alter. The prototype, run against a copy of the test output, passed `AlteredOperatorTest`, `LoadedOperatorSourceTest`, `OperatorOwnerLosesRightTest`, `GrantInOperatorReloadTest` and `SchemaCacheInvalidationTest` (31), `ApplicationTransactionTest`, `PreparedPlanRecompileTest` and `CatalogRollbackSnapshotTest` (110), and the coverage scripts `AggregateOperatorRecompile`, `Operators`, `Views`, `ApplicationTransactions`, `SystemCatalogOperators`, `SessionTables` and `SessionAndProcessScopedTables`. The prototype's change to `AddOperator` was in that run.

Declare the stack as `System.Collections.Generic.Stack<...>`: `Stack` in `Plan.cs` is the runtime's own type.

## Decisions taken here

- **A rights change goes on marking operators.** The original ticket asked whether that recompile has a purpose left. It checks no rights, so probably not, but removing it would not have fixed the alter, the load or the application transaction, and the coverage script `AggregateOperatorRecompile` asserts that the recompile happens. With names settled it is harmless, so leave it.
- **An altered body belongs to the operator's library.** `alter` has bound names through the caller's library since 3.1, but the text is stored as the operator's, and this project already requires the running body to be the one a restart compiles. A body that names a session table is now told the name is unknown, or uses a stored table of that name if there is one.
- **`create` is unchanged.** It still refuses a stored object whose text names a session table, while the author is there to read the error.
- **A recompile may still pick a better overload** added to the operator's own library since it was written, as in 3.1.

## Outside this ticket

`bug-a-view-reads-the-callers-session-table` (backlog) is the same fault where a view is expanded into a query. It waits for this ticket and uses the same context.

## TODO

- Add the context to `Plan`, with a doc comment that states the rule and why.
- Add `CompileOperatorDefinition` and use it from the three callers; push the context in `LoadPersistentObject` and `AddOperator`; handle the session operator in `AddOperator`.
- `ServerProcess.PushLoadingContext` switches the session's library and suppresses warnings before the check that can throw `InvalidLoadingContext`, and callers push before their `try`, so a refusal would leave both changed. Move the check to the top. No case that reaches it was found, so it needs no test.
- Tests, in a new fixture `StoredObjectNamesTest` in `tests/DAE.Server.Tests` (the libraries are made with `CreateLibrary` and `RegisterLibrary`, as in `LibraryUpgradeRestartTest`):
  - after a rights change, an ordinary and an aggregate operator called from the other library, in both directions;
  - an alter run from the other library, in both directions, still right after a restart;
  - a stored operator loaded after a restart by a session that has a session table of a name it uses;
  - inside an application transaction, an operator that changes data uses the stored table although the caller has a session table of the name, and the session table is unchanged;
  - a session operator that changes data can be called inside an application transaction.
  - Give `Evaluate` text it has not seen before after a rights change (a comment is enough), or a cached plan answers and nothing is recompiled. An operator that changes data cannot be called through `Evaluate` in D4, which refuses it for its characteristics; use `Execute`.
- Migration note in `docs/migration-notes/d4-language.md` (3,647 words of its 4,000; use a child page if the entry does not fit): an altered body is bound in the operator's library, and a caller's session table or current library no longer changes what a stored operator uses. Something like `alter operator`, `alter aggregate operator`, `create session table`, `SetLibrary` in the `Look for` cell. Then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- No architecture page needs the text: the three that could hold it are within 13 words of their limit, and the doc comment on `Plan` is where a reader will look.
- Run `StoredObjectNamesTest`, `AlteredOperatorTest`, `LoadedOperatorSourceTest`, `OperatorOwnerLosesRightTest`, `GrantInOperatorReloadTest`, `SchemaCacheInvalidationTest`, `ApplicationTransactionTest`, `CatalogRollbackSnapshotTest`, `PreparedPlanRecompileTest` and the coverage scripts `AggregateOperatorRecompile`, `Operators`, `Views`, `SystemCatalogOperators`, `ApplicationTransactions`, `SessionTables` and `SessionAndProcessScopedTables` (by exact name: `Name~Session` matches slow, unrelated fixtures), split into two or three filtered runs at the same time.
