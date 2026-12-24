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
- No test covers the native interface: neither that `WrapException` still sends the stack, nor the removed fallback in `NativeCLIException`, which nothing in the tree calls.
- A Release build was not run.
- For most errors a remote client still cannot see where on the server the fault was. That is the settled choice above.
