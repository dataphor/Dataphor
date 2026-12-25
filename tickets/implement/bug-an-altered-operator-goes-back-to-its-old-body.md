description: Replacing the body of a stored operator with an alter statement works only until the server restarts or its owner's rights change, and in some cases not even until then. Make the altered body the one the server runs, stores, scripts and recompiles.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Language.D4/D4Emitter.cs, src/engine/DAE/Debug/SourceUtility.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs, tests/DAE.Server.Tests/LoadedOperatorSourceTest.cs, docs/architecture/how-an-error-is-reported/the-source-text.md, docs/migration-notes/d4-language/printed-and-scripted-d4.md, docs/migration-notes/extensions-catalog.md
difficulty: hard
repro: verified
----
# An altered operator keeps its old text, and its new body is only half compiled

## Cause

An operator written in D4 keeps the text it was created with: `Operator.DeclarationText` and `BodyText`, or four pieces for an aggregate operator. The store, `Script` and both recompile methods read that text. `AlterOperatorNode` and `AlterAggregateOperatorNode` (`DDLNodes.cs`) never change it.

They also compile the new body with a short sequence of their own instead of the one `Compiler.CompileCreateOperatorStatement`, `RecompileOperator` and `RecompileAggregateOperator` use. That sequence leaves out binding, the check for compile errors, and the refresh of everything derived from the body. Until the text was looked at, nobody saw this, because the next restart or recompile put the old body back.

So the fix has two halves, and the first is not safe without the second: a body that does not compile must not be written into the stored text, because the operator would then fail to load after a restart.

## Measured

All on 2026-12-24, through `dataphor d4 run --in-process`, at `3d4ff9c0`.

| Case | Result today |
|---|---|
| `POp` altered from `result := 1` to `result := 2`, then restarted | 1 |
| `Script` of an altered operator, or altered aggregate operator | the old text |
| Aggregate operator altered to add 100 a row, then `GrantRightToUser('System.CreateTable', 'Admin')` | 100 before the grant, 1 after it |
| Altered body that reads a table: `result := Count(T1)` | the call fails: *Device "<no device>" does not support retrieval for the table variable "General.T1"* |
| Altered body with a compile error: `result := NoSuch(1)` | the alter succeeds, and the call returns no value |
| `CO(A : Integer)` altered from `result := A` to `A := A + 5; result := A`, called with 1 | 1, with no error |
| Host-class operator altered to a D4 body | the alter succeeds, and the class still runs |
| Host-class block of an aggregate operator altered to a D4 block | the same |
| `alter class` on one block of a mixed aggregate operator (some blocks D4, some host classes) | `Script` still names the old class |
| Aggregate operator altered so that it no longer reads `T1` | `T1` still cannot be dropped |
| Aggregate operator altered to read `T1`, then rolled back | `T1` cannot be dropped |
| Error raised on line 4 of a script, inside an altered body, by an operator created on line 3 of it | reported on line 6 |

Reading the code explains most of the table:

- **The table read** fails because the alter never calls `BindOperatorBlock` (or `BindAggregateOperatorBlock`).
- **The compile error** is left in `program.Plan.Messages`, which nothing checks.
- **`CO`** fails because `CompileOperatorBlock` marks a by-value operand `Modifier.Const` when the body does not assign to it. The alter compiles against the operand as the old body left it, and the resulting compile error is lost the same way.
- **The host-class cases** happen because `ClassDefinition` is left in place, and every reader prefers it to `BlockNode`.
- **The dependencies** of an aggregate operator are only ever added to, with no undo instruction.
- **The line number** is counted from the alter script but added to the position of the create statement.

Two more were read in the code and not seen to misbehave: an aggregate operator's `Initialization.StackDisplacement` is not updated, and the characteristics the compile works out (`IsLiteral`, `IsFunctional`, `IsDeterministic`, `IsRepeatable`, `IsNilable`) are recorded on a temporary operator and dropped.

## Expected behaviour

- After an alter that replaces a body or a block, the new body is what the server runs, stores, scripts and recompiles. That includes a body that replaces a host class; the ticket authorises that change in what the statement does.
- The author's formatting and comments inside the new body are kept.
- An alter whose body does not compile raises the compile error, and leaves the operator as it was, whether or not the program catches the error.
- Rolling the alter back restores everything the alter changed.
- An error inside an altered body is reported at a position in the text the operator now has.
- An alter that changes only tags leaves the text and the compiled body alone.

## Design

**Write the new text first, then compile from it.** The body that runs is then the one a restart would produce, and positions agree with the text without any adjustment, because line 1 is the `create operator` line, as it is for a recompile.

**1. Capture the new block's text at compile time.** `CompileAlterOperatorStatement` and `CompileAlterAggregateOperatorStatement` copy each replaced block out of `plan.SourceContext.Script` with `SourceUtility.CopySection` and the block's `LineInfo`, and put it on the node. The parser sets that position from `begin` to the end of `end`. The plan's source context is not available when the node executes. Keep the text on the node and not on the parsed statement, which `StatementChangeCheck` requires to stay unchanged. Where the plan has no source context, emit the block with `D4TextEmitter` between `begin` and `end`.

**2. Build the operator's new text when the node executes.** Start from the current `SourceText`. Where there is none (a host-class operator, or one compiled without a source context), emit `EmitStatement(EmitMode.ForCopy)` with its metadata removed, parse that, and cut it into pieces the way `Compiler.ProcessSourceContext` does.

- Operator: the declaration, then the new block.
- Aggregate operator: replace only the altered pieces. A piece runs from its keyword to the next keyword, while the captured text starts at `begin`, so write the keyword back and put a line break before and after the block: `endaggregation` would not parse.
- A block altered with `alter class`: the piece is the keyword and the class definition as it is after the change. `D4TextEmitter` has `EmitClassDefinition` but cannot be handed a `ClassDefinition` on its own; add a way to.
- An operator that is still entirely host classes afterwards keeps no text, as today.

**3. Compile it with the code the recompiles use.** Take the inner part of `RecompileOperator` and of `RecompileAggregateOperator` (parse the text, attach the signature's dependencies, compile, bind, `CheckCompiled`, assign, `DetermineRemotable`, apply the characteristic tags) out into methods the alter nodes call too. What differs for an alter:

- It checks rights, against the user the altering plan runs as. The recompile's `PushATCreationContext` turns rights checks off and must stay outside the shared part. The `NOTE: accepted tradeoff` there belongs to the recompile only.
- It uses a `Plan` of its own, as the recompile does. An error left in `program.Plan.Messages` would be raised again by the next execution of the same prepared alter.
- Before compiling it sets each operand's modifier back to what the declaration says, so that the compiler works out `const` again. Where the operator had no text, treat `Const` as `In`: the author's choice is not known, and by-value is always safe. Call `OperandsChanged` after.
- Before compiling it sets the five characteristics back to what `Operator.InternalInitialize` gives, because a compile only ever lowers them.
- A D4 block that replaces a host class clears that block's `ClassDefinition`.
- `alter tags` in the same statement is applied before the compile, so that `DAE.IsLiteral` and the like count now as they would after a restart.

**4. One undo record for the whole operator.** Add an undo instruction to `CatalogDeviceSession` that takes a snapshot before anything changes and restores all of it: the text pieces, the locator, each block's node, class definition, stack displacement and line information, the operands' modifiers, the characteristics, `IsRemotable`, `ShouldRecompile` and the dependencies. The same snapshot puts the operator back when the compile fails, inside or outside a transaction. It replaces `AlterOperator`, `AlterOperatorBlockNode` and `SetOperatorBlockNodeInstruction`, which have no other callers.

- `AlterClassDefinitionInstruction` changes the `ClassDefinition` object it holds in place, and the `OperatorBlock.ClassDefinition` setter stores a clone. Restoring a clone would leave an earlier instruction in the same transaction undoing an object nobody uses. Take the full snapshot for `alter class` on an operator as well, or restore by reference.
- Record it under the same condition as the others: `LOGDDLINSTRUCTIONS`, in a transaction, and not loading.

**5. The locator becomes the operator's own.** Set it to `new DebugLocator(DebugLocator.OperatorLocator(DisplayName), 0, 0)`, which is what an operator created by an ad-hoc script has. The new text is part create statement and part alter statement, so it is in no document and a position in one would be wrong. The debugger's `GetSource` already answers an operator locator with the operator's text. The cost: a breakpoint set in the document that created the operator no longer stops in it once it has been altered.

### Rejected

- **Clearing the text**, so that everything falls back to emitting the compiled body. It is smaller, but loses the author's formatting and comments, and the positions in the body would match nothing.
- **Compiling the block from the alter script and shifting its positions afterwards.** It keeps two ways of compiling a body, which is the cause of most of the table above.

## Overlaps

- `bug-an-operator-is-recompiled-with-its-callers-names` changes which library names are resolved in, in the two methods step 3 takes apart. An alter has the same question: it resolves names in the caller's current library, and a restart in the operator's own. That ticket owns the answer. If it lands first, keep what it did in the shared part; otherwise leave the resolution as it is.
- `debt-snapshot-cannot-see-users-rights-and-operator-bodies` counts `AlterOperator` among fifteen cases the rollback snapshot cannot see. The snapshot reads `EmitStatement(EmitMode.ForCopy)`, which returns the kept text, so the case should become visible here. Update that ticket's count and its section on operator bodies.
- `bug-changing-a-host-class-needs-no-host-right` is about `alter class` needing no right to name a host class. Not part of this ticket.
- `alter class` on an operator or block that has a D4 body fails with a null reference (*A nil was encountered where a value was expected*) and changes nothing. Leave it failing; step 2 must not turn it into a half-made change.

## Tests

One fixture, `AlteredOperatorTest`, in `tests/DAE.Server.Tests`. `LoadedOperatorSourceTest` shows how to restart a server in a test and how to give a script a locator. One case per behaviour:

- An altered operator and an altered aggregate operator keep the new body and its comment across a restart, in the result and in `Script`.
- The same after a rights change. `Evaluate` needs a string it has not been given before, or the cached plan is used and nothing recompiles.
- An altered body can read a table.
- An altered body can assign to a parameter that the old body did not, and the caller's variable keeps its value.
- A body that does not compile raises the error, and the operator still runs and scripts as before.
- A D4 body replaces a host class.
- `alter class` on one block of a mixed aggregate operator shows in `Script`.
- Rolling back an altered aggregate operator restores its text and its dependencies: a table only the altered body read can be dropped.
- An error inside an altered body names a line of the operator's own text.

In `CatalogRollbackSnapshotTest`, change `AlterOperator` from `CaseTheSnapshotCannotSee` to `Case`, correct the comment above it and the count in the fixture's remarks, and add an `AlterAggregateOperator` case.

## TODO

- Write the reproductions and see them fail.
- Capture the block text in the two compile methods.
- Take the shared compile out of the two recompile methods, with no change to what a recompile does.
- Add the snapshot undo instruction and remove what it replaces.
- Rewrite the two alter nodes over them.
- Update `CatalogRollbackSnapshotTest` and `debt-snapshot-cannot-see-users-rights-and-operator-bodies`.
- Say in `docs/architecture/how-an-error-is-reported/the-source-text.md` what text and position an altered operator has; the page limit is 1,500 words, checked by `python tools/docs-size-check/check_size.py`.
- Add the migration notes. In `d4-language/printed-and-scripted-d4.md`: an altered body now lasts, a body that does not compile is now an error, and a D4 body now replaces a host class (`alter operator`, `alter aggregate operator`). An application that altered an operator, and whose old body has come back since, gets the altered one when its script is next run. In `extensions-catalog.md`: the removed public methods `CatalogDeviceSession.AlterOperator` and `AlterOperatorBlockNode`. Run `python tools/docs-migration-notes/check_notes.py`.
- Build, then run with `--filter`: the new fixture, `CatalogRollbackSnapshotTest`, `LoadedOperatorSourceTest`, `OperatorOwnerLosesRightTest`, `OperatorCharacteristicTagTest`, `DeviceClassAttributeNameErrorTest`, `DeviceClassAttributeRerunTest`, `DeviceClassAttributeRollbackTest`, and the scripts `Operators`, `OperatorText`, `OperatorSourceText`, `AggregateOperators`, `AggregateOperatorRecompile`, `DebugBreakpoints` and `DebugStepping`. Name them in the handoff.
