description: When a call into the Dataphor server fails, the server passes the error on in a way that erases where inside the server it actually happened, so the diagnostic stack a client or log shows starts at the server's entry point rather than at the fault.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/Engine.cs, src/engine/DAE/Server/ServerSession.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerPlan.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs
tradeoffs: Purely diagnostic. No error text, type or code changes, and the server log already captures the full stack before the rethrow when logging is on, so it buys only better client-side and log-off diagnostics for a 121-site mechanical edit.
----
Found while planning `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it`, which fixes the five `throw exception;` rethrows in the engine's cleanup loops and leaves this one out because it is a separate rule: nothing is replaced here, only the stack is lost.

## What is wrong

The engine's API methods end with `catch (Exception E) { throw WrapException(E); }`. `Engine.WrapException` (`src/engine/DAE/Server/Engine.cs`) logs the exception when logging is on and returns **the same object**, and `throw <expression>;` then resets that object's stack trace to the rethrow line. Whatever reads `StackTrace` afterwards gets a stack that starts at the API method (`ServerSession.StopProcess`, `ServerProcess.Execute`, …) and not at the node or device that failed. That includes `DataphorFaultUtility`, which copies it into the fault's `ServerContext`, the client's exception dialog under *Server Context*, and a log written later. Count: `grep -rn "throw WrapException(" src --include=*.cs | wc -l` gives 121 (2026-12-18). There are also 29 `throw <name>;` rethrows of a caught variable in `src` (`grep -rn "throw [a-zA-Z]*[eE]xception;\|throw E;" src --include=*.cs | wc -l`), 5 of which the ticket above fixes.

## What should hold

An exception the engine passes on unchanged keeps the stack it was thrown with. The fix belongs at the one seam: since `WrapException` never substitutes a different exception, the sites can become `{ WrapException(E); throw; }`, or `WrapException` can rethrow through `ExceptionDispatchInfo` itself. Prefer one of these over editing 121 sites by hand differently. A test needs only one API call whose failure originates in a named inner frame, asserting that frame appears in the caught exception's `StackTrace`.
