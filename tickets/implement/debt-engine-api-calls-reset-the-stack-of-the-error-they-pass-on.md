description: When a call into the Dataphor server fails, the server passes the error on in a way that erases where inside the server it actually happened, so the diagnostic stack a client or log shows starts at the server's entry point rather than at the fault. Make the few places every error passes through keep the original stack.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Base/ExceptionUtility.cs, src/engine/DAE/Server/Engine.cs, src/engine/DAE/Schema/Device.cs, src/engine/Server/Server/RemoteServer.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs, src/engine/Base/DataphorException.cs, tests/DAE.Server.Tests/ErrorStackTraceTest.cs, docs/architecture/how-an-error-is-reported.md, docs/migration-notes/extensions-engine.md, tools/docs-migration-notes/pages.tsv
----
Found while planning `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it` (now complete), which fixed the rethrows in the engine's cleanup paths and left this one out because it is a separate rule: nothing is replaced here, only the stack is lost.

## What is wrong

An error's *server context* is its .NET stack trace: `DataphorException.GetServerContext()` (`src/engine/Base/DataphorException.cs`) returns `StackTrace` unless a copy constructor captured one, and `DataphorFaultUtility.ExceptionToFault` (`src/engine/DAE/Contracts/DataphorFaultUtility.cs`) sends it to the client, where the exception dialog shows it under *Server Context*. Two seams reset it on every error, because both do `throw <the same object>;`, which restarts the object's stack at the throw line:

1. **The `WrapException` methods every API call ends with.** 126 sites read `catch (Exception E) { throw WrapException(E); }` (`grep -rn "throw WrapException(" src --include=*.cs` gives 121, plus 5 in `ServerBatch.cs` spelled `throw _script.Process.ServerSession.WrapException(E);`, plus 2 in `libraries/SQLDevice/Source/SQLDeviceCursor.cs` spelled `throw _deviceSession.WrapException(exception);`; measured 2026-12-18). There are three families, and every one of the 128 call sites throws the result inside the `catch` that caught its argument - nothing calls any of them for the return value alone (checked: `grep -rn "WrapException(" src libraries samples tests --include=*.cs`):
   - `Engine.WrapException` (`src/engine/DAE/Server/Engine.cs`, public): logs when `LogErrors` is on and returns **the same object, always**. `ServerSession`, `ServerProcess`, `ServerPlan`, `ServerCursor` forward to it; `ServerBatch` calls the session's.
   - `DeviceSession.WrapException` (`src/engine/DAE/Schema/Device.cs`, public, the comment above it says all device-layer exceptions come through it): replaces the exception with a new `DeviceException` on a connection or transaction failure (setting `StopError`), otherwise returns the same object.
   - `RemoteServer.WrapException` (`src/engine/Server/Server/RemoteServer.cs`, public static, behind the `RemoteServer*` classes the WCF service calls): returns the same object when it is remotable (any `DataphorException`), otherwise a new `DataphorException` copying it.
2. **`PlanNode.Execute`'s catch** (`src/engine/DAE/Runtime.Instructions/PlanNode.cs`, under `WRAPRUNTIMEEXCEPTIONS`, which is defined): it decides what to throw, `toThrow`, and ends with `throw toThrow;`. For a `RuntimeException` (with or without a locator yet) and for a `DataphorException` of `User` severity or already carrying a server context, `toThrow` **is** the caught object, so every plan node an error passes through restarts its stack. Fixing only the `WrapException` seam would therefore move the visible start from the API method to the outermost plan node - still not the node that failed.

## Design (decided)

Fix the seams, not the sites; no call site changes.

- **Add one helper** to `ExceptionUtility` (`src/engine/Base/ExceptionUtility.cs`, assembly `Alphora.Dataphor`, which already uses `ExceptionDispatchInfo` in `CleanupErrors.ThrowIfAny`): `public static Exception RethrowIfUnchanged(Exception caught, Exception passedOn)` - if `passedOn` is the same object as `caught` (`ReferenceEquals`), `ExceptionDispatchInfo.Throw(caught)`, which keeps the stack it was thrown with and appends the current frames after a `--- End of stack trace from previous location ---` line; otherwise return `passedOn` for the caller to throw (a new exception, whose inner exception keeps its own stack). The name is a suggestion; keep the semantics.
- **The three `WrapException` methods pass the exception on themselves**: `Engine.WrapException` logs as now and then rethrows through `ExceptionDispatchInfo.Throw(exception)` (it never substitutes, so it never returns); `DeviceSession.WrapException` ends `return ExceptionUtility.RethrowIfUnchanged(exception, InternalWrapException(exception));` (the original argument, captured before the two `if`s reassign the local - keep a separate variable); `RemoteServer.WrapException` ends `return ExceptionUtility.RethrowIfUnchanged(exception, EnsureRemotableException(exception));`. Each keeps its `Exception` return type, so every `throw X.WrapException(E);` site compiles and behaves as before except for the stack: when the method passes the object on unchanged it throws, and the site's own `throw` is never reached. Rewrite each method's doc comment to say so ("passes the exception on: rethrows it, keeping its stack, or returns the replacement for the caller to throw"). The forwarders (`ServerSession`, `ServerProcess`, `ServerPlan`, `ServerCursor`, `RemoteServerSession`/`Process`/`Plan`/`Cursor`/`Batch`) need no change. `EnsureRemotableException` itself stays as it is: it is a conversion, not a pass-on, and other code may call it.
- **`PlanNode.Execute`**: we are inside the catch there, so a bare rethrow is available and cheaper than `ExceptionDispatchInfo`, and adds no separator line per node: replace the final `throw toThrow;` with `if (ReferenceEquals(toThrow, exception)) throw; throw toThrow;` (keep the `program.Yield(this, true)` before it). Note the `SetLocator` branch sets `isNew = true` on the **same** object, so the test must be reference identity, not `isNew`. Leave the `ControlError` branch's `throw exception;` alone: a control error is `exit`/`break`/`continue` flow, its stack is never shown, and it sits under the CA2200 `NOTE:` in `Compiler.cs` (see below).

Why not `{ WrapException(E); throw; }` at the sites: it is only correct where the method never substitutes (the `Engine` family), so the device and remote families would still need the helper, and it is 126 edits instead of four. Why not leave the public methods returning and add a new rethrowing method: every in-tree caller already throws the result, and a second method beside a `WrapException` that silently loses the stack leaves the trap for the next site.

This is a visible change to three public members that a custom C# extension can call (`SQLDeviceCursor` is the in-tree example of an extension doing so): one that called a `WrapException` method and did *not* throw the result would now get the exception thrown. That needs a migration-notes entry (below).

## Edge cases & interactions

- **Substituted exceptions keep today's behaviour.** A device connection or transaction failure (new `DeviceException`, `StopError` set first) and a non-remotable exception at the remote seam (new `DataphorException`) are still returned and thrown by the site, with a stack starting at the site; the original is their `InnerException` with its own stack intact. Verify by inspection.
- **Logging is unchanged.** `Engine.WrapException` logs before it rethrows, once per seam crossed, exactly as now (the double-logging tripwire on `when-cleanup-fails-too.md` still applies). Inspection.
- **`finally` blocks and `EndCall`.** The sites' `finally { EndCall(); }` blocks run whether the exception leaves through `ExceptionDispatchInfo.Throw` inside `WrapException` or through the site's `throw`; the order is the same. Inspection.
- **Nested seams.** An error crossing several API levels (cursor inside plan inside process, or engine then remote) gets one `--- End of stack trace from previous location ---` line per `ExceptionDispatchInfo` rethrow; plan nodes add none (bare `throw;`). Expected; the test asserts frames, never the exact text.
- **Trace length.** The kept trace now includes every plan node frame down to the fault. D4 call depth is bounded by `MaxCallDepth` (default 100, `Engine.DefaultMaxCallDepth`) and the WCF message limit is `int.MaxValue` (`DataphorServiceUtility.MaxMessageLength`), so a fault cannot fail to send for its size. Put a `NOTE:` tripwire at `RethrowIfUnchanged` (or at `ExceptionToFault`): if a deep recursion ever makes the server context unwieldy in the client dialog or the log, cap it in `ExceptionToFault`, not by dropping the stack.
- **Control-flow and caught-in-D4 errors.** A `try ... except` in D4 catches inside the plan; the bare `throw;` in `PlanNode.Execute` costs no more than `throw toThrow;`. No change to `ControlError`. Inspection.
- **Error identity.** The same object is thrown in every case it was before: no message, code, severity, locator, `Context` or inner exception changes. The coverage scripts `Exceptions`, `ErrorLocations`, `ErrorSource` and the error fixtures listed under Tests are the check.
- **Copy constructors.** `DataphorException(Exception, ...)` captures `exception.StackTrace` into `_serverContext` when it copies (`RemoteServer.EnsureRemotableException`, `DataphorFaultUtility` for a non-Dataphor exception). That copy now captures the kept stack; nothing to change.
- **The other `throw <variable>;` sites** (deferred first-failure loops such as `BaseList`, `DisposableList`, `MemoryDevice`, `Device.cs` near line 1856, and the nine CA2200 sites listed in the `NOTE:` in `src/engine/DAE/Compiling/Compiler.cs` near line 6422) are **out of scope**: filed as `debt-deferred-rethrows-reset-the-stack` in backlog. Do not touch the CA2200 `NOTE:`. `SQLConnection.WrapException`'s `throw exception;` is reachable only if an `InternalWrapException` override returns null, which none does; leave it.

## Test

One new fixture, `tests/DAE.Server.Tests/ErrorStackTraceTest.cs` (`InProcessTestFixture`, no libraries), one case - the reproduction of both seams at once:

- `Process.Execute("raise Error('boom');", null)` inside `Assert.Throws<DataphorException>` (or a catch). `Error` builds a `User`-severity `DataphorException` (`SystemNodes.cs`), and `RaiseNode.InternalExecute` (`ImperativeNodes.cs`) is the first throw of that object, so it is the frame the error happened in. Assert the caught exception's `StackTrace` contains `RaiseNode.InternalExecute` (the fault frame, kept across every `PlanNode.Execute` and across `ServerStatementPlan.Execute`'s `WrapException`) **and** `ServerProcess.Execute` (the API frame, so the trace runs from the fault to the entry point). Before the fix the first assertion fails: the trace starts at `ServerStatementPlan.Execute`. `InternalExecute` is a virtual override, so neither Debug nor Release inlines it away. Run it once before the change to see it fail.

The device and remote families use the same helper and are checked by inspection; no test for them (they would need a failing device or the client stack only to re-prove the helper).

## Docs

- `docs/architecture/how-an-error-is-reported.md` (876 words; cap 1,500): a short paragraph, next to where the opening paragraph says the server context is the .NET stack trace - an error passed on unchanged keeps the stack it was thrown with: inside a `catch` by a bare `throw;` (as `PlanNode.Execute` does), outside one by `ExceptionDispatchInfo.Throw`, which is what the `WrapException` seams do through `ExceptionUtility.RethrowIfUnchanged`; `throw exception;` on a caught object resets it. Run `python tools/docs-size-check/check_size.py`.
- Migration note on `docs/migration-notes/extensions-engine.md`: `Engine.WrapException`, `DeviceSession.WrapException` and `RemoteServer.WrapException` now throw the exception themselves, keeping its stack, when they pass it on unchanged, and return only a replacement; `Look for`: `WrapException`; what to do: nothing for `throw X.WrapException(e);` - code that called one for its return value without throwing must stop. **That page is at 3,849 words against a 4,000-word cap**: keep the entry under about 100 words, and if `check_size.py` fails, split the page into children as the rule says (never raise the cap). Add the entry's row to `tools/docs-migration-notes/pages.tsv` if that file keys entries (see `tools/docs-migration-notes/README.md`), then run `python tools/docs-migration-notes/check_notes.py`.

## Tests to run (implement stage, targeted)

`dotnet build Dataphor.slnx`, then:

- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ErrorStackTraceTest|FullyQualifiedName~ErrorLocationTest|FullyQualifiedName~ErrorSourceWindowTest|FullyQualifiedName~ErrorValueClientTest|FullyQualifiedName~RuntimeErrorSourceTest|FullyQualifiedName~CompileErrorSourceClientTest|FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~OutOfProcessProtocolTest|Name=Exceptions|Name=ErrorLocations|Name=ErrorSource|Name=ReproContextError"`
- `dotnet test tests/Common.Tests --no-build --filter FullyQualifiedName~CleanupFailureTest` (same file as the helper).

Review widens this (the transaction and device scripts every `WrapException` path crosses).

## TODO

- Run the new test against the unchanged code and record that it fails on the `RaiseNode.InternalExecute` assertion.
- Add `ExceptionUtility.RethrowIfUnchanged` with a doc comment and the trace-length `NOTE:`.
- `Engine.WrapException`: log, then `ExceptionDispatchInfo.Throw`; doc comment.
- `DeviceSession.WrapException`: keep the original argument in its own variable, end with `RethrowIfUnchanged`; doc comment.
- `RemoteServer.WrapException`: end with `RethrowIfUnchanged`; doc comment.
- `PlanNode.Execute`: `throw;` when `toThrow` is the caught object.
- Preserve each edited file's tabs, CRLF and byte-order-mark state.
- Architecture paragraph, migration-notes entry, the three doc checks (`check_size.py`, `check_notes.py`, `check_links.py` as in `.github/workflows/docs.yml`).
- Build, run the targeted tests above, record the filters in the handoff.
