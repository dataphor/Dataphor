description: If a user who wrote their own aggregate operator is granted or refused a right, the next use of that operator crashes the whole server. Make the operator keep working.
prereq: bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Schema/Operator.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/AggregateOperators.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-values.md
repro: verified
----
# Recompiling an aggregate operator overflows the stack

## What happens

Changing a user's or a role's rights marks every operator those users own for recompilation at its next use (`ServerCatalogDeviceSession.MarkUserOperatorsForRecompile`). For an aggregate operator written in D4, that next use ends the server process with a stack overflow, which nothing can catch.

Measured 2026-12-24 at `523b0f46` with `dataphor d4 run --in-process`:

```d4
create aggregate operator PAgg(AValue : Integer) : Integer
initialization
begin
	result := 0;
end
aggregation
begin
	var LByte := ToByte(AValue);
	result := result + 1;
end
finalization
begin
	result := result;
end;

GrantRightToUser('System.CreateTable', 'Admin');

begin
	var LN := PAgg(V from table { row { 3 V } });
end;
```

The process prints `Stack overflow.` and exits. Without the `GrantRightToUser` line the operator runs. An ordinary operator survives the same change.

## Two causes, one behind the other

Both are in `Compiler.RecompileAggregateOperator` (`src/engine/DAE/Compiling/Compiler.cs`, about line 7388).

1. **It clears `ShouldRecompile` last.** Its last compile step, `BindAggregateOperatorBlock`, builds a call to the operator being recompiled. `BuildAggregateCallNode` sees the flag still set and recompiles again, without end. `RecompileOperator`, for ordinary operators, clears the flag first and sets it back if the compile fails.
2. **It parses text that is not a statement.** With the first cause fixed, the operator fails with `Unknown identifier "initialization"`, and the same for `aggregation` and `finalization`: each stored block text begins with its keyword, and `ParseStatement` reads that as an identifier. So this path has never worked for an aggregate operator written in D4.

## Shape of the fix

A trial in a copy of the tree did both of these. The script above, using the value 300 so that `ToByte` fails, then reported its error at the right line and column of the aggregation block, and the coverage script `AggregateOperators` passed.

- Clear `ShouldRecompile` at the start and restore it to true on failure, as `RecompileOperator` does. The trial cleared it but did not restore it.
- Parse `SourceText` once as a `CreateAggregateOperatorStatement` and compile its `Initialization.Block`, `Aggregation.Block` and `Finalization.Block`. Lines are then relative to the declaration already, so the three negative `CompilingOffset` adjustments and their save-and-restore blocks go. This is the approach the prerequisite takes for ordinary operators.

Check two things the trial did not. `RecompileOperator` ends by leaving the flag set for an application-transaction operator used outside an application transaction, where the aggregate version always clears it; decide which is right for an aggregate and say why. And an operator with some blocks in D4 and some as a host class must still recompile, each block being guarded by its own `ClassDefinition == null` test.

## TODO

- Fix both causes as above.
- Add the reproduction as a coverage case: a D4 aggregate operator still gives the right answer after a rights change, and an error in its aggregation block is reported at the right line. A script of its own is safer than a case in `AggregateOperators`, because a regression ends the test process rather than failing one case. Give it a manifest entry.
- Add a migration note to `docs/migration-notes/d4-values.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Build `Dataphor.slnx` and run the new script with `AggregateOperators`, `SerializationAggregateOperators`, `OperatorSourceText` and `SecurityLibrary`. Name the filters in the handoff.
