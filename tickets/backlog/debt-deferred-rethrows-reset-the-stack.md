description: A number of places in the engine and client remember an error, finish some other work, and then throw that error again in a way that erases where it originally happened, so the diagnostic stack shown for it points at the rethrow instead of the fault.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Base/BaseList.cs, src/engine/Base/DisposableList.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/client/DAE.Client/DataSet.cs, src/client/DAE.Client/DAEDataSet.cs, src/client/DAE.Client/DataphorConnectionFactory.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Language.D4/Parser.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/Server/Schema/LibraryUtility.cs, src/protocol/Client/Server/LocalServer.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs
tradeoffs: Purely diagnostic - no error text, type or code changes - and a `NOTE:` in Compiler.cs already records the decision to leave the catch-block half as it is until a diagnostic report needs the original throw site.
----
Left over from `debt-engine-api-calls-reset-the-stack-of-the-error-they-pass-on`, which makes the engine's two pass-on seams (the `WrapException` methods and `PlanNode.Execute`) keep an error's stack. Once that lands, the server context a client sees runs from the fault to the API entry point - except where the error crosses one of the sites below, each of which throws a caught object with `throw <variable>;` and so restarts its stack at that line.

## The sites (measured 2026-12-18 with `grep -rn "throw [a-zA-Z]*[eE]xception;\|throw E;" src --include=*.cs`, 22 hits)

**Deferred first-failure loops** - run every step, remember the first (or last) failure, throw it after the loop. Outside any `catch`, so the fix is `ExceptionDispatchInfo.Throw(exception)`, or `ExceptionUtility.CleanupErrors` (`src/engine/Base/ExceptionUtility.cs`), which already does that and also attaches the later failures instead of dropping them:

- `src/engine/Base/BaseList.cs` near line 540, `src/engine/Base/DisposableList.cs` near line 88
- `src/engine/DAE/Schema/Device.cs` near line 1856, `src/engine/DAE/Device.Memory/MemoryDevice.cs` near line 548
- `src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs` near lines 445 and 2364
- `src/client/DAE.Client/DataSet.cs` near lines 1797 and 1870
- `src/client/DAE.Client/DataphorConnectionFactory.cs` near line 97 (rethrows the last connection failure after trying every server)

**Catch-block rethrows of the caught object (warning CA2200)** - the fix is a bare `throw;`. The `NOTE:` in `src/engine/DAE/Compiling/Compiler.cs` near line 6422 lists nine of them (three in `Compiler.cs`, `Language.D4/Parser.cs`, `Runtime.Instructions/PlanNode.cs`'s control-error branch, `Server/ServerTransaction.cs`, Server's `Schema/LibraryUtility.cs`, Client's `Server/LocalServer.cs`) and says to change all nine together if a diagnostic report ever needs the original throw site; `src/client/DAE.Client/DAEDataSet.cs` near line 825 has the same shape. Doing this ticket is that revisit, and the `NOTE:` goes with it.

**A D4 re-raise** (added by the seam ticket's implement stage, 2026-12-18): `RaiseNode.InternalExecute` (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs`) ends `throw (Exception)program.Stack.ErrorVar;`. For `raise Error(...)` that is the error's first throw and is right; for a bare `raise;` inside a D4 `except` handler the error variable holds the error the handler caught, already thrown once, so its stack restarts at the raise node and the frames down to the original fault are lost. `ExceptionDispatchInfo.Throw` keeps them in both cases (on an exception never thrown it behaves as `throw`), but an error *value* can be stored and raised more than once, so check what each later raise should show.

**Not in scope:** sites that throw a *new* exception held in a variable (`LocalPlan.cs`, `LocalProcess.cs`, `SQLConnection.cs`'s `localException`), whose stack starts where it is thrown and whose inner exception keeps its own.

## What should hold

The same rule as the seam ticket: an exception passed on unchanged keeps the stack it was thrown with. Behaviour otherwise identical: the same object, the same order of cleanup steps. A loop converted to `CleanupErrors` reports the first failure where the old code may have kept the last (check each loop) - that is the rule `when-cleanup-fails-too.md` already states, but say so per site.

**Class-level guard to consider first:** making CA2200 an error in `Directory.Build.props` stops the catch-block half from coming back; it cannot see the deferred-loop half.
