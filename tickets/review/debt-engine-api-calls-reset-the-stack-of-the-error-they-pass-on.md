description: When a call into the Dataphor server fails, the server used to pass the error on in a way that erased where inside the server it actually happened, so the diagnostic stack started at the server's entry point rather than at the fault. The few places every error passes through now keep the original stack; this needs a review pass.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Base/ExceptionUtility.cs, src/engine/DAE/Server/Engine.cs, src/engine/DAE/Schema/Device.cs, src/engine/Server/Server/RemoteServer.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, tests/DAE.Server.Tests/ErrorStackTraceTest.cs, docs/architecture/how-an-error-is-reported.md, docs/migration-notes/extensions-engine.md, tools/docs-migration-notes/pages.tsv
----
## What changed

An error's stack trace is its *server context* (`DataphorException.GetServerContext()`). Two seams restarted it with `throw <the same object>;` on every error; both now keep it. No call site changed: the 128 `throw X.WrapException(e);` sites compile and behave as before except for the stack.

- **`ExceptionUtility.RethrowIfUnchanged(caught, passedOn)`** (`src/engine/Base/ExceptionUtility.cs`, new public static): if `passedOn` is `caught` (reference identity) it calls `ExceptionDispatchInfo.Throw(caught)`, otherwise it returns `passedOn` for the caller to throw. Carries the trace-length `NOTE:` tripwire.
- **`Engine.WrapException`** logs as before, then `ExceptionDispatchInfo.Throw(exception)`; it never returns (the trailing `return exception;` is only there because the compiler does not treat `[DoesNotReturn]` as unreachable).
- **`DeviceSession.WrapException`** (`src/engine/DAE/Schema/Device.cs`) keeps the argument in `caught` before the two `if`s reassign `exception`, then ends `return ExceptionUtility.RethrowIfUnchanged(caught, InternalWrapException(exception));`. A connection or transaction failure is still a new `DeviceException` (with `StopError` set first), returned and thrown by the site.
- **`RemoteServer.WrapException`** ends `return ExceptionUtility.RethrowIfUnchanged(exception, EnsureRemotableException(exception));`. `EnsureRemotableException` is unchanged.
- **`PlanNode.Execute`**'s catch now ends `if (Object.ReferenceEquals(toThrow, exception)) throw; throw toThrow;` after `program.Yield(this, true)`. Identity, not `isNew`, because the `SetLocator` branch marks the caught object itself as new. The `ControlError` branch's `throw exception;` is untouched, as is the CA2200 `NOTE:` in `Compiler.cs`.
- Doc comments on all three `WrapException` methods say they pass the exception on: rethrow it keeping its stack, or return the replacement.

What a trace looks like now for `raise Error('boom');` through `IServerProcess.Execute` (observed once with a temporary print, since removed): `RaiseNode.InternalExecute` → `PlanNode.Execute` → `Program.Execute` → `ServerStatementPlan.Execute`, one `--- End of stack trace from previous location ---` line, then `Engine.WrapException` ← `ServerSession.WrapException` ← `ServerPlan.WrapException` ← `ServerStatementPlan.Execute` ← `ServerProcess.Execute`. Before, it started at `ServerStatementPlan.Execute`. The forwarder frames (`ServerSession`/`ServerPlan.WrapException`) now show in every trace; that is the cost of rethrowing from inside the method rather than at the site, and the design accepted it.

## Test

- `tests/DAE.Server.Tests/ErrorStackTraceTest.cs`, one case, `AnErrorPassedOnUnchangedKeepsTheFrameThatRaisedIt`: `raise Error('boom');` through `Process.Execute`; asserts the caught `DataphorException.StackTrace` contains `RaiseNode.InternalExecute` (the fault frame, kept across every `PlanNode.Execute` and the engine seam) and `ServerProcess.Execute` (the entry point). Run against the unchanged code first: it failed on the first assertion, the trace starting at `ServerStatementPlan.Execute`, as the ticket predicted. Passes now.
- The device and remote families share the helper and were checked by inspection only, as the ticket decided.

## Tests run (implement stage, targeted)

After `dotnet build Dataphor.slnx` (0 errors, no warnings from the edited files):

- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ErrorStackTraceTest|FullyQualifiedName~ErrorLocationTest|FullyQualifiedName~ErrorSourceWindowTest|FullyQualifiedName~ErrorValueClientTest|FullyQualifiedName~RuntimeErrorSourceTest|FullyQualifiedName~CompileErrorSourceClientTest|FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~OutOfProcessProtocolTest|Name=Exceptions|Name=ErrorLocations|Name=ErrorSource|Name=ReproContextError"` - 41 passed, 1 skipped (`Exceptions`, a recorded known failure matching its manifest entry), exit code 0.
- `dotnet test tests/Common.Tests --no-build --filter FullyQualifiedName~CleanupFailureTest` - 5 passed, exit code 0.
- `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py` (400 entries, 0 errors), the docs workflow's `check_links.py` command (0 errors), `python tools/path-hygiene-check/check_paths.py` (0 findings).

**Review should widen this** to the transaction and device scripts every `WrapException` path crosses (`Transaction.*`, the memory and catalog device fixtures, `SQLDeviceCursor`'s path via the device translation goldens), since a seam every engine call ends with changed.

## Checked by inspection

- Every one of the 128 call sites passes the exception its own enclosing `catch` caught and throws the result (scripted scan over `src`, `libraries`, `samples`, `tests`; the only non-`throw` hits are the forwarders and doc comments). `ServerPlan.Evaluate` assigns `exception = E` first, same object.
- `finally { EndCall(); }` blocks run either way; the order is unchanged.
- The same object is thrown in every case it was before: no message, code, severity, locator, `Context` or inner exception changes.
- `NativeCLIUtility.WrapException` is a different method (always builds a new `NativeCLIException`) and is untouched.

## Docs

- `docs/architecture/how-an-error-is-reported.md`: one paragraph after the opening one (page now 1,060 words, cap 1,500), stating the rule, naming `RethrowIfUnchanged`, and stating plainly that a remote client sees the server's stack only for an exception copied on the way out (see the gap below).
- `docs/migration-notes/extensions-engine.md`: one 79-word entry, `Look for` `WrapException`; page about 3,930 of 4,000 words. `pages.tsv` row added (key `c7a033b3b382`).

## Known gaps and things found

- **A remote client does not receive the server context at all for most errors.** `DataphorFaultUtility.ExceptionToFault` copies the `ServerContext` *field*, which only a copy constructor fills, not `GetServerContext()`; an error raised as a `DataphorException` in the first place crosses the wire with none, and the client's dialog then prints the client's own stack under `Server Context`. So this ticket's fix reaches the server log, in-process callers and D4's `GetDetailedErrorDescription`, but not a remote client's dialog. Not fixed here: sending the server stack to every client is a disclosure and size choice, and the same utility serializes stored `System.Error` values. Filed as `tickets/backlog/bug-a-remote-client-shows-its-own-stack-as-the-server-context.md`.
- **D4's bare `raise;` in an `except` handler** rethrows the caught error object from `RaiseNode.InternalExecute` (`throw (Exception)program.Stack.ErrorVar;`), restarting its stack. Same class as the deferred rethrows; appended as an arm to `tickets/backlog/debt-deferred-rethrows-reset-the-stack.md` (and its `files:`), not fixed here.
- The ticket's premise that the fault "sends it to the client" was only true for exceptions copied at the remote seam; the design did not depend on it, so the work went ahead as specified.
- Breaking surface: a custom C# extension that called one of the three public `WrapException` methods for its return value without throwing it now gets the exception thrown. The migration note covers it; no in-tree caller does that.
