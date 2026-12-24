description: Replacing the body of a stored operator with an alter statement works only until the server restarts or its owner's rights change; then the operator silently goes back to its old body.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs
repro: verified
----
# An altered operator keeps its old text

## What happens

An operator written in D4 keeps the text it was created with (`Operator.DeclarationText` and `BodyText`; an aggregate operator keeps four pieces). `alter operator X() begin ... end` and `alter aggregate operator` replace the compiled body and leave that text alone. Everything that reads the text then sees the old body:

- the catalog store, so the operator has its old body after a restart
- a recompile, which follows any change to the owner's rights
- `Script`, and so a catalog or library export

No error is raised at any point.

Measured 2026-12-24 with `dataphor d4 run --in-process`. `POp` was created with `result := 1` and altered to `result := 2`. `PAg`, an aggregate operator, was created adding 1 per row and altered to add 100.

| When | `POp()` | `PAg` over one row |
|---|---|---|
| After the alter, same server | 2 | 100 |
| After a restart | 1 | 1 |
| After `GrantRightToUser('System.CreateTable', 'Admin')`, same server | 1 | not measured |

`Script('POp()')` straight after the alter returned the text with `result := 1`.

`DDLNodes.cs` at `418a5d45`, the commit this port started from, does not touch the text either, so this is not a regression of the port.

## Expected behaviour

After an alter that replaces a body, or a block of an aggregate operator, the new body is what the server runs, stores, scripts and recompiles. Rolling the alter back restores the old text as well as the old body.

## What to know before designing it

- The site is the two alter nodes, `AlterOperatorNode` and `AlterAggregateOperatorNode`, with `CatalogDeviceSession.AlterOperator` and `AlterOperatorBlockNode`, which hold the undo instructions.
- An operator with no text is already handled: `EmitStatement` and both recompile methods then emit the compiled body as D4. Clearing the text is therefore one possible fix. It loses the author's formatting and comments, and the positions errors and breakpoints use would no longer match the text. The other is to write the new body's own text into the kept text.
- An alter whose block is a host class changes the class definition, and the text of a mixed aggregate operator names its host classes, so that text goes stale the same way.
- `debt-snapshot-cannot-see-users-rights-and-operator-bodies` records that the rollback test cannot see an operator's body. Kept text that follows the body would give it something to compare.
