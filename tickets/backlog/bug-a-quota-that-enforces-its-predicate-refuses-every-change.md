description: The documented setting that makes a "first N rows" view accept only rows that belong in it does not work. With it on, every insert or update through the view fails with an internal error.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/QuotaNode.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, docs/developers-guide/d4-table-operators.md
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: The setting is off by default, it has failed this way since a 2012 commit, and no application is known to use it, so nobody may be waiting for it.
----
# A quota that enforces its predicate refuses every change

A quota is D4's `return`: `T return 3 by { K }` is the first three rows of `T` in the order of `K`. The Developer's Guide says that the modifier `EnforcePredicate` controls "whether or not the new row must satisfy the quota condition" (`docs/developers-guide/d4-table-operators.md`). The default is `false`, and a change is then passed on unchecked, which works.

## What happens

Measured 2026-12-25 with `dataphor d4 run --in-process`, Debug, no device, over `T { I : Integer, K : Integer, key { I } }` with a few rows:

| Statement | Result |
|---|---|
| `insert row { 5 I, 50 K } into (T return 9 by { K })` | inserted |
| `insert row { 5 I, 50 K } into ((T return 9 by { K }) with { EnforcePredicate = 'true' })` | *Unable to cast object of type '…InTableNode' to type '…ExpressionStatementNode'* |
| `update ((T return 9 by { K }) with { EnforcePredicate = 'true' }) where I = 2 set { K := 21 }` (the key here was `{ I, K }`) | the same |
| `var W := 9;` and the insert into `(T return W by { K }) with { EnforcePredicate = 'true' }` | *A nil was encountered where a value was expected*, caused by *Object reference not set to an instance of an object* |
| `var W := 2;` and the insert into `((T where I >= W) return 9 by { K }) with { EnforcePredicate = 'true' }` | the same |

## Cause

All of it is in `QuotaNode.EnsureValidateNode`, which builds the check while the statement runs.

- It asks the compiled check for an `ExpressionStatementNode`. The check is an expression, so there is none. The cast was added by commit `df9e6a4a` (2012, *Removed compiler-external references to Compiler.Bind and Compiler.BindNode*).
- It compiles without the names the statement had, so a variable in the quota or beneath it is unknown. The other places that finish a statement at run time replay the saved names with `TableNode.PushSymbols` and push the row with `TableNode.PushLookupRow`; `SemiTableNode`'s `EnsureRightExistsNode` in `JoinNodes.cs` is the pattern.
- It calls the row `ARow`, a name a variable or a column can also have. `PushLookupRow` gives a name nothing else has.

## What it should do

An insert or an update that leaves the new row outside the quota is refused with the existing error `RowViolatesQuotaPredicate`, and any other is accepted. A variable in the quota's count, or in the expression beneath it, means what it means in the statement.

One point needs settling. The check asks whether the new row is among the first N of *the present rows and the new row together*. For an update the present rows still include the old version of the row being changed. By reading, not measured: with rows 10 and 20, `return 2 by { K }`, changing 20 to 21 would be refused, although after the change the row is one of the first two. The old row has to be left out of the check for an update.
