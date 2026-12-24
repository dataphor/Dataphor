description: When an error happens on the server and is shown on a client connected over the network, the part of the error report labelled "Server Context" usually shows where the client received the error rather than where on the server it happened, so the one diagnostic meant to locate a server fault points at the wrong machine.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Base/DataphorException.cs, src/engine/Base/ExceptionUtility.cs, src/engine/Server/NativeCLI/NativeCLIUtility.cs, src/protocol/NativeCLI/NativeCLIException.cs, src/engine/DAE/Streams/Conveyor.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs, tests/DAE.Server.Tests/DataphorFaultChainTest.cs, tests/Common.Tests/CleanupFailureTest.cs, docs/architecture/how-an-error-is-reported.md, docs/migration-notes/d4-language/what-an-error-carries.md, docs/migration-notes/extensions-platform.md, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md
repro: verified
difficulty: easy
----
**Settled by the gardener, 2026-12-24:** never present the client's stack as the server's, and do not start sending the server's stack to clients. Do not reopen that choice, and do not change what `DataphorFaultUtility.ExceptionToFault` puts in a fault.

## Reproduced

A temporary test ran three scripts through the shipped client stack (`ProtocolClient`) against a server in a child process (`OutOfProcessInstance`) and printed `ExceptionUtility.DetailedDescription` of what the client caught. The test is deleted.

| Script | Level | `ServerContext` field | Printed under `---- Server Context ----` |
|---|---|---|---|
| `raise Error('boom');` | `DataphorException` | null | the client's frames: `ClientProcess.Execute`, `LocalProcess.Execute`, then the test's own |
| `var LX : Integer := 1 div 0;` | outer `DataphorException` | null | the client's frames, as above |
| the same | inner (a copied `DivideByZeroException`) | set | the server's frames: `IntegerDivNode.InternalExecute`, `PlanNode.Execute` |
| `select NoSuchThing;` | `CompilerException` | null | the client's frames, as above |

## Cause

`DataphorException.GetServerContext()` returns the `ServerContext` field and, where that is null, the exception's own `StackTrace`. The fallback assumes the process holding the exception is the server. A fault carries only the field, which is null for any error the engine raised as a `DataphorException`, so the client rebuilds the exception with a null field, throws it, and the fallback answers with the client's stack. `ExceptionUtility.InternalDetailedDescription` prints that under the `Server Context` heading. The fallback also mislabels an error the client raised itself, such as a communication failure.

## The fix

An exception cannot tell which process it is in, so stop guessing: the server context is what was recorded as one, and an exception's own stack is labelled as a stack trace.

- **`DataphorException.GetServerContext()`** returns the field, or `String.Empty` where it is null. No fallback to `StackTrace`.
- **`ExceptionUtility.InternalDetailedDescription`**: for a `DataphorException`, print `---- Server Context ----` when `GetServerContext()` is not empty; otherwise, when `StackTrace` is not null, print it under `---- Stack Trace ----`, the heading the same method already uses for every other exception type. The server log, a library's suspect reason and an in-process client therefore keep the stack they show today, under a heading that is true in every process. A remote client's dialog keeps its own stack, no longer called the server's.
- **`DataphorException`'s two copy constructors** (`(Exception)` and `(Exception, Exception)`): when the copied exception is a `DataphorException` with a `ServerContext`, keep that; otherwise take `StackTrace` as now. Today they overwrite it, so a relaying server that copies a rebuilt error replaces the original server's context with its own.
- **`NativeCLIUtility.WrapException`** (`src/engine/Server/NativeCLI/`) runs on the server and calls `GetServerContext()` for its fallback. Write the fallback out there (`ServerContext`, else `StackTrace`, else empty), so that what the native interface sends does not change.
- **`NativeCLIException.GetServerContext()`** (`src/protocol/NativeCLI/`) has the same fallback and the same defect for a level the server sends no context for (`WrapException` builds a foreign exception's level without one). Remove the fallback there too. Nothing in the tree calls it.

### Alternatives rejected

- **Writing an empty string into the `ServerContext` field when a fault is rebuilt.** `PlanNode.Execute` (`src/engine/DAE/Runtime.Instructions/PlanNode.cs`, the `dataphorException.ServerContext != null` test) reads the field to decide whether to wrap an error in a `RuntimeException`. A non-null field would change the error a D4 program sees from a server link. Leave the rebuilt field null.
- **A "came from a server" flag on the exception.** It would leave errors the client raised itself mislabelled, and a stored `System.Error` value, rebuilt by the same utility (`Conveyor.cs`) and then raised on the server, would lose its stack from the server log.

## Tests

- `tests/DAE.Server.Tests/DataphorFaultChainTest.cs` is the lowest layer that shows the bug; no server is needed. Throw and catch a `DataphorException`, send it through `ExceptionToFault` and `FaultToException`, throw and catch the result, then assert that `GetServerContext()` is empty and that `DetailedDescription` has no `Server Context` heading. It fails today.
- In the same fixture: an error whose field is set keeps exactly that text through two round trips with a throw between them, and through a copy constructor. This pins the server-link rule.

An out-of-process case is not needed: the table above is the evidence, and the seam is the pair of static methods.

## TODO

- Add the tests and see the first one fail.
- Change `DataphorException`, `ExceptionUtility`, `NativeCLIUtility` and `NativeCLIException` as above. Preserve each file's byte-order mark, tabs and line endings.
- Correct the `ErrorConveyor` remarks in `src/engine/DAE/Streams/Conveyor.cs`: they say a fault carries the server-side stack in `ServerContext`, which holds only for a level that was copied.
- Check the `NOTE:` above `ExceptionUtility.RethrowIfUnchanged`: it says where to cap a long "server context" and should still read correctly.
- Update `docs/architecture/how-an-error-is-reported.md`: the definition of server context in its second paragraph, the last sentence of its third, and the two headings `DetailedDescription` prints. The page is 1,179 words against a limit of 1,500; run `python tools/docs-size-check/check_size.py`.
- Add migration notes, then run `python tools/docs-migration-notes/check_notes.py`:
  - `docs/migration-notes/d4-language/what-an-error-carries.md`: the changed heading in the text that the dialogs, the server log and `System.Diagnostics.GetDetailedErrorDescription` show. Look for `---- Server Context ----`, `GetDetailedErrorDescription`.
  - `docs/migration-notes/extensions-platform.md`: `GetServerContext()` on `DataphorException` and `NativeCLIException` no longer falls back to the stack; code that wants it reads `StackTrace`. Look for `GetServerContext`.
- Correct the entry in `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md` that begins "An error a client is told about now arrives with its whole chain of causes": it says every level always carried the server-side stack in `ServerContext`, which is false for levels that were already Dataphor exceptions. The page is at 3,988 of 4,000 words, so the correction must not lengthen it.
- Run `dotnet build Dataphor.slnx`, then the targeted tests: `DataphorFaultChainTest`, `ErrorStackTraceTest`, `RuntimeErrorSourceTest`, `ConnectionExceptionMessageTest` and `CoreWcfProtocolTest` in `tests/DAE.Server.Tests`, and `CleanupFailureTest` in `tests/Common.Tests`.
