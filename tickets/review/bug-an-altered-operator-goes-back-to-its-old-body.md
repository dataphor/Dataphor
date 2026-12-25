description: Replacing the body of a stored operator with an alter statement used to last only until the server restarted or its owner's rights changed. The altered body is now the one the server runs, stores, scripts and recompiles, and a body that does not compile is refused. Review the change.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Device.Catalog/CatalogStore.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Schema/OperatorSnapshot.cs, src/engine/DAE/Language.D4/D4Emitter.cs, tests/DAE.Server.Tests/AlteredOperatorTest.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs, docs/architecture/how-an-error-is-reported/the-source-text.md, docs/architecture/sessions-processes-plans.md, docs/migration-notes/d4-language/printed-and-scripted-d4.md, docs/migration-notes/extensions-catalog.md, tools/docs-migration-notes/pages.tsv
difficulty: hard
repro: verified
----
# An altered operator keeps its new body

## The defect

An operator written in D4 keeps the text it was created with, and the store, `Script` and both recompiles read that text. `alter operator` and `alter aggregate operator` never changed it, so a restart or a change to the owner's rights brought the old body back. They also compiled the new body with a short sequence of their own that left out binding, the check for compile errors, and the refresh of everything derived from the body. An altered body that read a table therefore failed when it was called, one that did not compile was accepted, and one given to a host-class operator was ignored.

## How it works now

The alter writes the new text first and compiles the operator from it, with the code the recompiles use. What runs is therefore what a restart would produce, and a position in the body is a position in the text the operator keeps.

- **Text.** `CompileAlterOperatorStatement` and `CompileAlterAggregateOperatorStatement` copy each new block out of the script onto the plan node (`BlockText`, or `InitializationText`, `AggregationText` and `FinalizationText`). `Compiler.AlterOperator` and `AlterAggregateOperator` put it into the operator's text at execution. An operator with no text is first given the text its definition is emitted as (`EnsureSourceText`).
- **Compile.** `CompileOperatorBody` and `CompileAggregateOperatorBlocks` are the inner parts of the two recompile methods, moved out and called by both. `CompileAlteredOperator` sets up the plan for an alter: a plan of its own, with rights checked as the user running the alter, and with the parameters' modifiers, the characteristics and the dependencies reset first.
- **Undo.** `CatalogDeviceSession.ChangeOperator` takes an `OperatorSnapshot`, runs the change, and restores the snapshot if the change throws or the transaction is rolled back. `AlterOperator`, `AlterOperatorBlockNode` and `SetOperatorBlockNodeInstruction` are gone.
- **Position.** The operator's locator becomes `operator:<name><signature>`.

## Look at these first

These were not in the implement ticket, or go further than it asked.

- **One right check is skipped in `BuildAggregateCallNode`.** Binding an aggregate operator builds a call to it, which checks the `Execute` right. Without the exception, a user with `Alter` but not `Execute` was refused, although that alter worked before. The check is skipped only while the operator being called is the one the plan is creating.
- **`CatalogStore.UpdatePersistentObject` now writes the locator columns of the `DAEOperators` row.** Before, that row was written only at creation, so the `Operators` system table would have gone on naming the creating document. It runs for every update of an operator, not only an alter.
- **`alter tags` is inside the same undo record when a block is altered.** A body that does not compile therefore leaves the tags alone too.
- **`DAE.IsOrderDependent` and `DAE.Initialization.StackDisplacement` are read again when an aggregate operator's block is altered**, as a restart reads them.
- **The snapshot does not lower `ShouldRecompile`** when it restores, because another session may have changed the owner's rights in between.
- **The commented-out block in `RecompileAggregateOperator` was dropped** when the code moved. The rest of the move is meant to change nothing about a recompile.

## Known gaps and limits

- **Names in an altered body are resolved in the caller's current library**, and in the operator's own after a restart. `bug-an-operator-is-recompiled-with-its-callers-names` owns that; its last bullet now names the methods to change.
- **Compiler warnings about an altered body are not reported.** Before, they were left in messages nothing read.
- **A compile error names the operator's locator and a line of the text that was refused**, not a line of the alter script. The operator does not keep that text, so the source the error carries is what shows the line.
- **Another session can see a half-changed operator while the alter compiles**, as it can during a recompile. No lock was added.
- **`alter operator` with a body on an aggregate operator is now a syntax error.** It used to compile the body as the aggregation block, wrongly.
- **`alter class` on a block that has a D4 body still fails with a null reference** and changes nothing, as the implement ticket asked.
- **A plan with no source context has no permanent test.** The block is then emitted from the parsed statement. Nothing in the product was found that reaches it; it was run once with a throwaway test and gave the right text.
- **Also run only by a throwaway test:** a session operator, the same prepared alter executed twice, a prepared alter that fails and then succeeds, and an altered operator called in an application transaction. All gave the right answers.

## Tests

`AlteredOperatorTest` is new: 11 methods, 12 cases. At the starting commit, all 11 cases written by then failed as the implement ticket's table says; `AnAlterChecksTheRightsOfTheUserRunningIt` was added afterwards.

| Test | What it verifies |
|---|---|
| `AnAlteredOperatorKeepsItsNewBodyAcrossARestart` | the result, the author's text with its comment, and the locator in `Operators` |
| `AnAlteredAggregateOperatorKeepsItsNewBodyAcrossARestart` | the same result and text, with an initialization that declares a variable |
| `AnAlteredBodyIsTheOneCompiledAgainAfterARightsChange` | both kinds of operator |
| `AnAlteredBodyCanReadATable` | binding, for both kinds |
| `AnAlteredBodyCanAssignToAParameterTheOldBodyDidNot` | the caller's variable keeps its value |
| `AnAlterThatDoesNotCompileLeavesTheOperatorAsItWas` (2 cases) | the error and the source it carries; body, text and tags unchanged when the program catches it |
| `AD4BodyReplacesAHostClass` | a whole operator, and one block of an aggregate operator |
| `AnAlterChecksTheRightsOfTheUserRunningIt` | a table the user may not read is refused; `Alter` without `Execute` is enough |
| `AnAlteredHostClassShowsInTheScriptOfAMixedAggregateOperator` | `alter class` on one block |
| `RollingBackAnAlteredAggregateOperatorRestoresItsTextAndItsDependencies` | together with an `alter class` earlier in the same transaction |
| `AnErrorInsideAnAlteredBodyNamesALineOfTheOperatorsOwnText` | locator, line and source |

`CatalogRollbackSnapshotTest`: `AlterOperator` is now a case the snapshot can see, and `AlterAggregateOperator` is new. The cases it cannot see went from fifteen to fourteen, and `debt-snapshot-cannot-see-users-rights-and-operator-bodies` says so.

## What was run

`dotnet build Dataphor.slnx` in Debug, then these with `--filter` on `tests/DAE.Server.Tests`. All passed and every process exited 0, so the statement-change check is clean as well.

- `AlteredOperatorTest`, `LoadedOperatorSourceTest`, `OperatorOwnerLosesRightTest`, `OperatorCharacteristicTagTest`: 17
- `CatalogRollbackSnapshotTest`: 102
- `DeviceClassAttributeNameErrorTest`, `DeviceClassAttributeRerunTest`, `DeviceClassAttributeRollbackTest`, `SQLiteStoreContractTests`, `RuntimeErrorSourceTest`, `ErrorLocationTest`: 31
- Coverage scripts `Operators`, `OperatorText`, `OperatorSourceText`, `AggregateOperators`, `AggregateOperatorRecompile`, `DebugBreakpoints`, `DebugStepping`, `ApplicationTransactions`, `SecurityLibrary`, `ErrorPositions`, `ErrorSource`: 11

The documentation checks for links, page sizes, migration notes and quoted source all pass, and so does the path check.

Not run: Release, and the SQL Server and PostgreSQL catalog stores. `UpdatePersistentObject` is shared by all three stores, so `MSSQLStoreContractTests` and `PGSQLStoreContractTests` are worth running where a server is configured, although neither alters an operator.
