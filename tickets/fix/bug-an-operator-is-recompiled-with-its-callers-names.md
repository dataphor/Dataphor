description: After a user's rights change, an operator they own can start calling a different operator of the same name, or stop working, depending on which library the person calling it is working in.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerSession.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs
repro: verified
----
# A recompile resolves names in the caller's library

## What happens

Changing a user's or a role's rights marks every operator those users own, and the next call compiled to one compiles it again (`Compiler.RecompileOperator`, and `RecompileAggregateOperator` for aggregate operators). An unqualified name in the body is resolved through the session's current library (`Plan.NameResolutionPath`). When the operator was created that was its own library. When it is recompiled it is whatever library the caller happens to be in.

Measured 2026-12-24 with `dataphor d4 run --in-process`, on two libraries, the second requiring the first. Each has an operator `PName()` that returns its library's name, and one of them has `PCallsName()`, whose body is `result := PName();`.

| `PCallsName` is in | Caller's current library | Before a rights change | After it |
|---|---|---|---|
| the required library | the library that requires it | its own `PName` | error: the operator "cannot reference object ... because the referenced library is not required by the referencing library" |
| the library that requires the other | the required library | its own `PName` | the other library's `PName`, with no error |

The second case is the worse one. The recompiled operator is the one every caller shares: once it had been called from the required library, a call from its own library answered with the wrong `PName` too. The first case fails on every call until someone calls the operator from its own library, which was measured for an aggregate operator.

## Expected behaviour

A recompiled operator refers to what it referred to when it was created, whoever calls it.

## What to know before designing it

- Both recompile methods need the same thing, so it should be written once.
- `ApplicationTransaction.AddOperator` has the same need and meets it by pushing `new LoadingContext(operator.Owner, operator.Library.Name, false)`, which switches the session's current library. Two things to settle before copying it: `ServerProcess.PushLoadingContext` throws `InvalidLoadingContext` when the process is already in a real loading context, which a recompile may be; and a session operator has no library.
- A test has to give `Evaluate` a string it has not seen before. The plan of a string already evaluated is reused after a rights change, and the call then does not recompile anything.
- The recompile a rights change causes may have no purpose left. It checks no rights, and the project's owner decided on 2026-12-24 that it should not (`an-operator-keeps-a-right-its-owner-has-lost`). If nothing else depends on it, not marking the operators (`ServerCatalogDeviceSession.MarkUserOperatorsForRecompile`, the only place that sets the flag from outside the compiler) removes this ticket's trigger, and the rights-change half of `bug-an-altered-operator-goes-back-to-its-old-body`. That was read in the code and not tried.
- An alter of an operator's body resolves names in the caller's current library too, and a restart resolves them in the operator's own. `bug-an-altered-operator-goes-back-to-its-old-body` made the alter statements share the recompile's code and left this question alone, so the answer given here should cover them. The shared parts are `Compiler.CompileOperatorBody` and `CompileAggregateOperatorBlocks`, which are given a plan that is already set up; the plan is set up in `RecompileOperator`, `RecompileAggregateOperator` and `CompileAlteredOperator`. That an alter has the problem was read in the code and not tried.
