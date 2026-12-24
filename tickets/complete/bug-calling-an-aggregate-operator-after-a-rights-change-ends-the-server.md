description: If a user who wrote their own aggregate operator was granted or refused a right, the next use of that operator crashed the whole server. The operator now keeps working.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/AggregateOperatorRecompile.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorPositions.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# Recompiling an aggregate operator

Complete. Changing a user's or a role's rights marks every operator those users own, and the next call compiled to one compiles it again. For an aggregate operator that overflowed the stack and ended the server process, whether its blocks were D4, host classes or some of each.

## What landed

In `Compiler.RecompileAggregateOperator`:

- The recompile flag is cleared first, because the last step builds a call to the operator being recompiled, and building a call to a flagged operator recompiles it. If the compile fails, the flag, the three compiled blocks and the recorded dependencies are put back.
- The operator's text is parsed whole, as `RecompileOperator` does. An operator that kept no text is recompiled from its emitted statement.
- The binding step uses the recompile's own plan, so the sorts and types it uses are recorded as the operator's dependencies and not the caller's.
- The flag ends as it does in `RecompileOperator`. Today that always clears it for an aggregate operator.

In `Compiler.RecompileOperator`, from this review: a failed recompile puts the recorded dependencies back.

The coverage script `AggregateOperatorRecompile` covers all of it except the no-text path with D4 blocks, which no known statement reaches.

## Review findings

**Fixed in this pass**

- **A failed recompile lost dependencies, for ordinary and aggregate operators.** Both methods clear the operator's dependency list before compiling and left it as far as the failed compile got. The catalog store writes that list whenever the operator is saved, so altering a tag after a failed recompile stored 6 dependencies in place of 8, and the server no longer knew the operator used the missing objects. This was there before the ticket for ordinary operators. Both now restore the list (`RestoreDependencies`). It has no migration note of its own: nothing an application contains would show it.
- **Restoring the flag after a failed recompile had no test**, which the handoff listed as a gap. The script now makes a recompile fail by adding an overload that changes what the operator's body calls. It checks that two calls report the same error, that dependencies survive an alter of a tag for both kinds of operator, and that the aggregate operator answers correctly once the overload is dropped. With the flag not restored the script fails; before the dependency fix it failed with "6 dependencies, not 8". With only the ordinary operator's fix taken out, it fails on that operator's count.

**Filed**

- `blocked/an-operator-keeps-a-right-its-owner-has-lost`: the recompile that a change of rights causes does not check rights, so an operator still reads a table its owner may no longer read. It was so in 3.1 and the user's guide contradicts itself about it, so it is a decision for the owner.

**Checked, nothing to change**

- *The binding step in its own plan.* It runs with the owner's security context and an empty symbol table, as at creation. The caller's right to execute the operator is still checked in the caller's plan first.
- *Stack displacement.* It is set after the binding step where creation sets it before. The binding step does not read it.
- *Mixed blocks.* `alter aggregate operator` changes a class definition in place and never adds or removes one, so a block cannot change between D4 and host class and leave the parsed statement without the block being compiled.
- *Another session calling during a recompile.* It can get a mix of old and new blocks, compiled from the same text. Every caller already binds the shared block nodes again when it compiles a call, so this adds no new kind of sharing.
- *The three tickets the implement stage filed.* The code they name reads as they describe. Their measurements were not repeated.
- *Documentation.* The migration note matches the behaviour. No architecture page describes the recompile. `docs/users-guide/security.md` is the subject of the blocked ticket.
- *Tripwires:* none recorded. No finding was conditional on a later change.

**What was run**

`dotnet build Dataphor.slnx`: no errors. In `tests/DAE.Server.Tests`, both exit code 0:

- Before the dependency fix, one ring wider than the implement stage (824 passed, 20 skipped by their records): the aggregate, operator, error-position, debugger, security, application-transaction and operator-serialization scripts, with `GrantInOperatorReloadTest`, `LoadedOperatorSourceTest`, `OperatorCharacteristicTagTest`, `PreparedPlanRecompileTest`, `SystemRightRegistrationTest`, `DebuggerSessionTest`, `CatalogRollbackSnapshotTest`, `ParserRoundTripCorpusTest` and `MetadataTagNameTest`.
- After it (684 passed, 19 skipped): `AggregateOperatorRecompile`, `AggregateOperators`, `ErrorPositions`, `OperatorSourceText`, `SecurityLibrary`, `Operators`, `GrantInOperatorReloadTest`, `ParserRoundTripCorpusTest` and `MetadataTagNameTest`.

The migration-notes and documentation size checks pass.

## Still open, each with its own ticket

- `bug-an-altered-operator-goes-back-to-its-old-body`
- `bug-an-operator-is-recompiled-with-its-callers-names`
- `bug-an-aggregate-operator-that-writes-fails-in-an-application-transaction`
