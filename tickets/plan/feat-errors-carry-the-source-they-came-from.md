description: When D4 code fails to compile or fails while running, the error gives a line and column but not the code itself. For code the user never saw (a statement built at run time, or a stored operator recompiled when it loads), that position points into text nobody can see. Make every such error carry the source it came from, all the way to the client.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/CompilerException.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs, src/engine/DAE/Contracts/DataphorFault.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerScript.cs, src/engine/DAE/Language.D4/D4Emitter.cs, docs/reference/error-codes.md
----
## Why

Source context is the most useful thing an error can carry when someone diagnoses a failure. The owner asked for this to be planned now rather than parked.

## What happens today

These facts are read from the code on 2026-12-17; the plan stage should re-read them.

- **Compile errors.** `CompilerException` (`src/engine/DAE/Compiling/CompilerException.cs`) carries `Line`, `LinePos` and `Locator`, and no source text. `Compiler.cs` around line 666 sets the locator from the plan's `SourceContext`, which does hold the whole script text (`ServerProcess.cs`, `ServerScript.cs`), but that text is never attached to the exception.
- **Run-time errors.** `RuntimeException` (`src/engine/DAE/Runtime/RuntimeException.cs`) has a `Context` property and a `GetDetails` that appends it. It is set only through the constructors that take a `PlanNode`, and `SetContext` stores emitted text only when that node has no line number. Otherwise it keeps just the line and position. Few call sites use those constructors.
- **Over the wire.** `DataphorFault.Context` exists. `DataphorFaultUtility` copies it from a `RuntimeException` on the way out (line 80) and rebuilds it on the way back (line 108). A `CompilerException` has no context to copy.

## Where it hurts most

These cases are inferred, not yet measured:
- A compile error in text the client never submitted: a statement built with `Execute`/`Evaluate` of a string, or an operator or other catalog object recompiled when it is loaded from the catalog store. GitHub issue #106 was one of these: its error named only object ids.
- A run-time error inside a stored operator, where the line is relative to an operator body the user is not looking at.

## Prior art

GitHub pull request #40 (2017, unmerged, against the old layout) sketched the compiler half. It added a `Context` property and an `ICodeContextException` interface, and filled them by re-emitting the statement with `D4TextEmitter` after compiling. Do not port it as is:
- it calls `Debugger.Break()` in a catch block;
- it re-emits on every error;
- it adds an unused resource string;
- it covers only compile errors, which is what its 2017 reviewer objected to.

## What the plan has to settle

- **Which text to attach.** Prefer the original source text from `SourceContext` where there is one; fall back to emitting the plan node (`SafeEmitStatementAsString`) only where there is no source. Decide how much: the failing statement, the failing line with some lines around it, or the whole script up to a size limit. A whole script on every error can be large.
- **Where it goes.** One mechanism for compile and run-time errors alike, perhaps a shared interface over both exception types. Then: does it go into the details text (`GetDetails`, which the client and `GetDetailedErrorDescription` show), into a field of its own, or both? And what happens to details text the base class already supplies?
- **The trip to the client.** Fill `DataphorFault.Context` for compile errors too, rebuild it on the client, and check what the Windows client's error dialog and Dataphoria show with it.
- **Compatibility.** No new error code is expected. Adding a member to an exception is additive. Changed details text is something users see, so the change owes a migration note on the matching page under `docs/migration-notes/`. The WCF fault shape should not need to change, because the field exists. If it does have to change, that is a compatibility surface: route it to `blocked/`.
- **Cost.** Building the context must cost nothing on the success path, so build it only when an error is raised.

## Tests it will owe

- An in-process test in `tests/DAE.Server.Tests`: compile a failing statement passed as a string through `Execute`/`Evaluate`, and assert the context comes back on the exception.
- The same through the client stack (`ClientStackTestFixture`), so the fault round trip is covered.
- A run-time failure inside a stored operator after a server restart, where the source has to come from the catalog rather than from the client.
