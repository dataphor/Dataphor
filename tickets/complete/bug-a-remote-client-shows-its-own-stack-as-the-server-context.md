description: When an error happened on the server and was shown on a client connected over the network, the part of the error report labelled "Server Context" usually showed where the client received the error rather than where on the server it happened; the label now appears only over a stack the server really sent.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Base/DataphorException.cs, src/engine/Base/ExceptionUtility.cs, src/engine/Server/NativeCLI/NativeCLIUtility.cs, src/protocol/NativeCLI/NativeCLIException.cs, src/engine/DAE/Streams/Conveyor.cs, tests/DAE.Server.Tests/DataphorFaultChainTest.cs, tests/DAE.Server.Tests/ErrorStackTraceTest.cs, docs/architecture/how-an-error-is-reported.md, docs/migration-notes/d4-language/what-an-error-carries.md, docs/migration-notes/extensions-platform.md, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: easy
----
**Settled by the gardener, 2026-12-24:** never present the client's stack as the server's, and do not start sending the server's stack to clients. Do not reopen that choice, and do not change what `DataphorFaultUtility.ExceptionToFault` puts in a fault.

## Cause

`DataphorException.GetServerContext()` fell back to the exception's own `StackTrace` where the `ServerContext` field was null. A fault carries only the field, and it is null for most errors the engine raises, so on a remote client the fallback answered with the client's stack, printed under `---- Server Context ----`.

## What changed

- **`DataphorException.GetServerContext()`** and **`NativeCLIException.GetServerContext()`** return the field, or an empty string. No fallback.
- **`ExceptionUtility.DetailedDescription`** prints `---- Server Context ----` for a `DataphorException` that has one, and otherwise the exception's own stack under `---- Stack Trace ----`, the heading other exception types already had.
- **`DataphorException`'s two copy constructors** keep the `ServerContext` of a copied `DataphorException` that has one; otherwise they take its `StackTrace` as before.
- **`NativeCLIUtility.WrapException`** runs on the server and has the old fallback written out, so what the native interface sends is meant to be unchanged.
- **Comments:** the `ErrorConveyor` remarks, the `NOTE:` above `RethrowIfUnchanged`, and the `ErrorStackTraceTest` remarks, which called the stack an error's server context.
- **Documentation:** the architecture page, a new migration entry on each of `what-an-error-carries.md` and `extensions-platform.md`, and a corrected sentence in the `client-and-provider.md` entry on chains of causes. The existing `System.Error` entry on `what-an-error-carries.md` made the same false claim and is corrected too. `pages.tsv` has the two new keys and the two changed ones.

A rebuilt error's `ServerContext` field is still null, deliberately: `PlanNode.Execute` tests it to decide whether to wrap an error in a `RuntimeException`, so filling it would change the error a D4 program sees from a server link.

## Tests added, both in `DataphorFaultChainTest`

Both failed before the fix, for the reason each describes.

- `AReceivedErrorDoesNotShowTheReceiversStackAsTheServerContext`: an error thrown, sent as a fault, rebuilt and thrown again has an empty server context, and its description has no `Server Context` heading and shows its own stack under `Stack Trace`.
- `ARelayedErrorKeepsTheOriginalServerContext`: a recorded server context survives two round trips with a throw between them, and each of the two copy constructors.

## Validation

- `dotnet build Dataphor.slnx` (Debug): 0 errors.
- `tests/DAE.Server.Tests`, filter `DataphorFaultChainTest|ErrorStackTraceTest|RuntimeErrorSourceTest|ConnectionExceptionMessageTest|CoreWcfProtocolTest` (each as `FullyQualifiedName~`): 38 passed.
- `tests/Common.Tests`, filter `FullyQualifiedName~CleanupFailureTest`: 5 passed.
- `check_size.py`, `check_notes.py`, `check_links.py` and `check_paths.py`: 0 errors.

## Known gaps

- The fix was not re-run through a server in a separate process. The ticket judged the pair of static fault methods enough, and its out-of-process evidence was taken before the fix.
- No test covers the removed fallback in `NativeCLIException`, which no product code calls.
- A Release build was not run.
- For most errors a remote client still cannot see where on the server the fault was. That is the settled choice above.

## Review findings

**Read:** the whole implement diff; every producer and reader of `ServerContext`; every caller of the two copy constructors; `PlanNode.Execute`'s wrapping test; both fault utilities; every document that mentions a server context or `GetDetailedErrorDescription`.

**Found and fixed (minor):**

- `NativeCLIUtility.WrapException` now holds the only code that puts an unrecorded server stack in what the native interface sends, and nothing tested it. Added `DataphorFaultChainTest.ANativeClientIsSentTheServersStack`, which wraps a thrown error, sends it as a native fault and checks that the server's stack arrives.

**Checked, nothing to change:**

- *Mislabelling by another route:* the copy constructors label the copied exception's stack as a server context, which would be wrong on a client. Their only callers are `DataphorFaultUtility.ExceptionToFault`/`ExceptionsToFaults` and `RemoteServer.EnsureRemotableException`, which report a server's errors. The exception is a client program that sends the server a `System.Error` value holding a foreign exception: its client stack would be recorded as a server context. This was so before the change and no code in the tree does it, so it is noted here only and no ticket is filed.
- *Error wrapping:* a rebuilt error's `ServerContext` is still null, so `PlanNode.Execute` decides as it did before. The copy constructors return non-null in every case where they did before.
- *Programs that read the heading:* nothing in the tree parses `---- Server Context ----`; the one other occurrence is a pasted report inside a comment in `DeferredConstraintChecking.d4`.
- *Documentation:* the architecture page and the migration entries match the code. The sample output on the `GetDetailedErrorDescription` page is out of date, but carries an accepted-tradeoff note and shows neither heading.
- *Resource cleanup, performance, type safety:* the change adds only string selection on the error path, so there was nothing to find.

**Major findings, new tickets and tripwires:** none; nothing found needs a design change or depends on a later condition.

**Validation:**

- `dotnet build Dataphor.slnx` (Debug): 0 errors.
- `tests/DAE.Server.Tests`: 111 passed, 0 failed, 2 skipped (`EntryLibrary` and `Exceptions`, recorded known failures that failed in their recorded way), exit code 0, 2 m 54 s. Filter: the implement stage's five fixtures plus `CompileErrorSourceClientTest`, `ErrorLocationTest`, `ErrorSourceWindowTest`, `ErrorValueClientTest`, `ConveyorTest`, `FailedRegistrationCleanupTest`, `NativeSession*`, `RemoteValidateTest`, `OutOfProcessProtocolTest` and `ContractParityTest`, and the scripts `EntryLibrary`, `ErrorLocations`, `ErrorSource`, `Exceptions`, `ReproContextError`, `ServerLink` and `DeferredConstraintChecking`.
- `tests/Common.Tests`, `CleanupFailureTest`: 5 passed.
- `check_size.py`, `check_notes.py`, `check_paths.py` and `check_links.py`: 0 errors.
- Not run: a Release build and the full suite, which CI runs, and a by-hand check against a server in another process.
