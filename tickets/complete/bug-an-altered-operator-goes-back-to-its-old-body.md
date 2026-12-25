description: Replacing the body of a stored operator with an alter statement used to last only until the server restarted or its owner's rights changed. The altered body is now the one the server runs, stores, scripts and recompiles, and a body that does not compile is refused.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Device.Catalog/CatalogStore.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Schema/OperatorSnapshot.cs, src/engine/DAE/Language.D4/D4Emitter.cs, tests/DAE.Server.Tests/AlteredOperatorTest.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs, docs/architecture/how-an-error-is-reported/the-source-text.md, docs/migration-notes/d4-language/printed-and-scripted-d4.md, docs/migration-notes/extensions-catalog.md
difficulty: hard
repro: verified
----
# An altered operator keeps its new body

## The defect

An operator written in D4 keeps the text it was created with, and the store, `Script` and both recompiles read that text. `alter operator` and `alter aggregate operator` never changed it, so a restart or a change to the owner's rights brought the old body back. The new body was also compiled without binding and without a check for compile errors.

## How it works now

- The alter writes the new text into the operator first and compiles the operator from that text, with the code the recompiles use (`Compiler.CompileOperatorBody` and `CompileAggregateOperatorBlocks`). Rights are checked as the user running the alter.
- `CatalogDeviceSession.ChangeOperator` takes an `OperatorSnapshot`, runs the change, and restores the snapshot if the change throws or its transaction is rolled back.
- The operator's locator becomes `operator:<name><signature>`, and the store's `DAEOperators` row is updated with it.

## Limits that remain

- Names in an altered body are resolved in the caller's current library: `bug-an-operator-is-recompiled-with-its-callers-names`.
- Compiler warnings about an altered body are not reported.
- Another session can see a half-changed operator while the alter compiles, as during a recompile.
- `alter operator` with a body is a syntax error for an aggregate operator, and `alter class` on a block written in D4 fails with a null reference. Both change nothing.

## Review findings

**Fixed in this pass**

- **`alter operator X(...) alter class "..."` on an aggregate operator still had the defect.** The statement is accepted there and means the class of the aggregation block. Where another block was in D4, the class changed on the running operator and not in the text, so `Script` showed the old class and a restart brought it back (measured: 102 after a restart where the new class gives 111). `Compiler.AlterOperator` now makes the change through `AlterAggregateOperator`. Reproduction: `AlteredOperatorTest.AlterOperatorOnAnAggregateOperatorKeepsTheNewClass`. The migration note has a sentence for it.
- **The lines that apply the characteristic tags were in three places.** The implement stage had moved them into `ApplyCharacteristicTags` for the recompiles; both create methods now call it too, with no change in behaviour.

**Filed**

- `bug-altering-an-operators-tags-waits-for-a-restart` (backlog): an alter that changes only tags such as `DAE.IsRemotable` does not affect the running operator until a restart. Measured, and older than this change.

**Checked, nothing found**

- *The points the handoff asked to have looked at.* The skipped `Execute` check applies only to the operator being compiled, so it opens no other operator. A parameter's `const` is not part of signature equality or its hash, so changing it cannot lose the operator in the catalog's maps. The snapshot restores the metadata and class definitions in a way that agrees with the undo records made earlier in the same transaction.
- *By hand, with `dataphor d4 run --in-process`, each with a restart:* comments beside the blocks and after the last `end`, one overload of two, a body that calls itself altered twice, a `var` parameter, a parameter of a table type (its locator contains colons), a session operator, an alter of an operator loaded from the store, and an alter inside a nested transaction rolled back at each level. All gave the right results and text.
- *The SQL Server catalog store*, which the implement stage had not run: an operator created and altered on LocalDB returned the altered result after a restart, and its `DAEOperators` row held the new locator. The PostgreSQL store was not run; it writes the row through the same generated statement.
- *Tests:* none cut. Each covers a separate behaviour and none verifies a mock.
- *Docs:* the architecture pages, both migration notes and the tickets the change edited match the code. The size, link, migration-note, quoted-source and path checks pass.
- *Tripwires:* none recorded. The limits above are either owned by a ticket or stated in the code or the documentation.

**What was run**

`dotnet build Dataphor.slnx` in Debug, then one set on `tests/DAE.Server.Tests` in five parallel groups. No failures, and every process exited 0, so the statement-change check is clean. It is wider than the implement stage's set because the review also touched the path every `create operator` takes.

- Operator, rollback and reload fixtures (`AlteredOperatorTest`, `LoadedOperatorSourceTest`, `OperatorOwnerLosesRightTest`, `OperatorCharacteristicTagTest`, `CatalogRollbackSnapshotTest`, `GrantInOperatorReloadTest`, `CreateStatementTagRerunTest`, `PreparedPlanRecompileTest`): 133 passed
- `ApplicationTransactionTest`, the catalog store, device class attribute, debugger session, error source and location, `StatementChangeCheckTest`, `CliCatalogCommandTest`, `ReferenceSignatureGoldenTest` and `MetadataTagNameTest` fixtures: 134 passed
- Coverage scripts for operators, aggregates, serialization, the system catalog and error positions: 16 passed
- Coverage scripts for the debugger, application transactions, security and transactions: 12 passed, 5 skipped (the manifest marks three as fragments and two as known failures)
- `LibraryRegistrationCorpusTest` and `ParserRoundTripCorpusTest`: 694 passed, 21 reported as skipped; both fixtures skip entries on lists they keep, and the 21 were not checked one by one

Not run: Release, which CI runs.
