description: If a user who wrote their own aggregate operator was granted or refused a right, the next use of that operator crashed the whole server. The operator now keeps working.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/AggregateOperatorRecompile.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorPositions.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# Recompiling an aggregate operator

Changing a user's or a role's rights marks every operator those users own, and the next call compiled to one compiles it again. For an aggregate operator that overflowed the stack and ended the server process, whether its blocks were D4, host classes or some of each.

## What changed

All of it is in `Compiler.RecompileAggregateOperator`.

- **The recompile flag is cleared first.** The last step, `BindAggregateOperatorBlock`, builds a call to the operator being recompiled, and building a call to a flagged operator recompiles it. If the compile fails, the flag is set again and the three compiled blocks are put back.
- **The operator's text is parsed whole**, as `RecompileOperator` does since the previous ticket. Each stored block text begins with its keyword (`initialization`, ...), which is not a statement, so the old path could never have worked for D4 blocks. The offset adjustments are gone. An operator that kept no text is recompiled from its emitted statement.
- **The binding step uses the recompile's own plan, not the caller's.** This was not in the ticket. With the caller's plan, a two-argument aggregate operator went from 10 recorded dependencies to 7 after a recompile, and an operator created with the first call to it recorded two sort dependencies that were not its own. With its own plan the dependencies are the same as after `create`.

**The question the ticket left open: the flag at the end.** It now follows the rule `RecompileOperator` uses, which leaves the flag set for an application-transaction copy compiled outside an application transaction. The reason for that rule applies to an aggregate operator too. Today the flag always ends clear, because no aggregate operator can be such a copy (see the backlog ticket below).

## Tests

`AggregateOperatorRecompile` is a new coverage script, separate because a regression ends the test process. After a change of rights it checks:

- the same answers from an operator with three D4 blocks, one with a D4 aggregation block between two host classes, and one with only host classes
- the same error text, position included, from the aggregation block and from the finalization block; `ErrorPositions` pins the position before the change
- the same number of recorded dependencies

At HEAD the script overflows the stack, and so does each of the three kinds of operator when it is the only one called. With the binding step put back in the caller's plan, it fails on the dependency count.

`Evaluate` reuses the plan of a string it has already seen, and a change of rights does not discard that plan. The script's first version passed its "same answers" check for that reason alone, so the strings now differ by a comment. Keep that if you edit it.

## What was run

`dotnet build Dataphor.slnx`: no errors. In `tests/DAE.Server.Tests`, all exit code 0:

- `Name=AggregateOperatorRecompile|Name=AggregateOperators|Name=ErrorPositions|Name=OperatorSourceText|Name=SerializationAggregateOperators`: 5 passed
- `Name=SecurityLibrary`: 1 passed
- `FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~MetadataTagNameTest`: 674 passed, 19 skipped (that fixture's recorded list)

The migration-notes, documentation size and documentation link checks pass. The path check found no path; its one finding is that it cannot read the implement ticket this one replaces, which stays tracked until the commit.

## Gaps

- **Restoring the flag after a failed recompile has no automated test.** It was checked by hand: an aggregate operator whose recompile fails because of the caller's library (second ticket below) gave the same error on two calls, then worked from its own library. That way of making it fail goes away when that ticket is fixed.
- **The path for an operator that kept no text was exercised only with host-class blocks.** No D4 statement was found that leaves D4 blocks without text.
- **Another session can use the operator while it is being recompiled**, and there is no lock, as for ordinary operators. It would get the old or the new blocks. This was read, not tested.
- `Parser.ParseAggregateOperatorDeclaration` has no caller left. It stays because it is public, like `ParseOperatorDeclaration`.

## Found on the way

All three were there before this ticket, and all were reproduced.

- `fix/bug-an-altered-operator-goes-back-to-its-old-body`: `alter operator` leaves the kept text alone, so the old body returns after a restart or a change of rights. For an aggregate operator the change of rights used to crash; now it silently brings the old blocks back.
- `fix/bug-an-operator-is-recompiled-with-its-callers-names`: a recompile resolves names in the caller's current library, for ordinary and aggregate operators.
- `backlog/bug-an-aggregate-operator-that-writes-fails-in-an-application-transaction`: a cast fails when an aggregate operator that writes data is called in an application transaction.
