description: A custom aggregate operator that changes stored data cannot be used while a form is holding its edits for a later save; the call fails with an internal error.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/engine/DAE/Compiling/Compiler.cs
repro: verified
severity: edge-case
likelihood: contrived
tradeoffs: An aggregate operator that writes to a table is an unusual thing to write, it has failed this way since before the port, and the failure is an error rather than a wrong answer.
----
# An aggregate operator is never translated into an application transaction

An application transaction holds a form's edits in shadow copies of its tables until the form is saved. An operator that is not functional, meaning it changes something outside itself, gets a shadow copy too, compiled against the shadow tables (`ApplicationTransaction.AddOperator`). That method parses the operator's text and casts the result to `CreateOperatorStatement`. For an aggregate operator the parser returns `CreateAggregateOperatorStatement`, which is not a subclass, so the cast fails.

Measured 2026-12-24 with `dataphor d4 run --in-process`: an aggregate operator whose aggregation block inserts a row into a table, called between `BeginApplicationTransaction(true, true)` and its rollback, failed with "Unable to cast object of type '...CreateAggregateOperatorStatement' to type '...CreateOperatorStatement'". An aggregate operator that only reads a table works there, because it is functional and so is not translated. The same cast is in the code at `418a5d45`, the commit this port started from.

## Expected behaviour

Either the aggregate operator is translated as an ordinary one is, so that its writes go to the shadow tables, or the call is refused with an error that says why.

## What to know

- `Compiler.CompileCreateAggregateOperatorStatement` does not read the `DAE.SourceOperatorName` tag, which is what marks an operator as a shadow copy, so correcting the cast is not enough.
- `Compiler.RecompileAggregateOperator` already ends with the rule a shadow copy needs, which is to stay marked for recompilation while it was compiled outside an application transaction. Its comment says no aggregate operator reaches that today; update it when one can.
