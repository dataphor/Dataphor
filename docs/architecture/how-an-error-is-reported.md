# How an error is reported

Where an error's position comes from, what source text it carries, everything that shows the two, and which error is reported when the cleanup after a failure fails too. Part of the [Dataphor architecture](../architecture.md).

An error the engine raises is a `DataphorException` (`src/engine/Base/DataphorException.cs`) carrying a severity, an error code, a message, a *details* string and a server context (the .NET stack trace). Two of its subclasses say where the error was: `CompilerException` for the semantic analysis of a statement, and `RuntimeException` for the execution of a plan node. Both implement `ILocatorException` — a locator, a line and a line position — and, since 4.0, `IContextException`, one member holding the source text the error came from. Both interfaces are declared in `src/engine/DAE/DAEException.cs`.

The server context is only useful if it starts at the fault. An error passed on unchanged keeps the stack it was thrown with: inside a `catch`, by a bare `throw;`, which is what `PlanNode.Execute` does when the exception it settles on is the one it caught; outside one, by `ExceptionDispatchInfo.Throw`, which is what the `WrapException` methods every engine, device and remote call ends with do, through `ExceptionUtility.RethrowIfUnchanged` (`src/engine/Base/ExceptionUtility.cs`), adding a `--- End of stack trace from previous location ---` line at each. `throw exception;` on an exception that has already been thrown restarts its stack at that line, which until 4.0 put the start of every error's trace at the method that received the call. A replacement - a `DeviceException` for a lost connection, a remotable copy of a foreign exception - starts a stack of its own and keeps the original, with its stack, as its inner exception. Across the wire the fault carries the `ServerContext` *field* rather than `GetServerContext()`, and that field is set only on a copy, so a remote client sees the server's stack only for an exception that was copied on the way out.

## The position

A **locator** names a source text and a line and position at which that text starts. There are three kinds — `program:<guid>` for dynamic or ad-hoc execution, `doc:<Library>:<Document>` for a script run from a document, and `operator:<name><signature>` for an operator body — and [sessions-processes-plans.md](sessions-processes-plans.md) describes how each is assigned and how an operator's body lines are offset into it.

At **run time** the locator comes from the stack. `Program.GetLocation` (`src/engine/DAE/Runtime/Program.cs`) pairs the failing node's line with `Stack.CurrentLocator`, which walks the window list from the innermost window *outward* to the first window that carries a locator. The walk is not a nicety: four run-time windows are pushed with no locator at all — the comparisons the compiler generates for two rows, for a compound scalar type and for a table comparison's two inclusion tests — being the implementation of a single operator with no source text of their own to name. Reading the current window's locator directly dereferenced a null for those and replaced the error being reported with *Could not determine the current location for program &lt;guid&gt;*. `GetLocation` also catches everything and falls back to the program's own locator for the same reason: it is called to *place* an error, so a failure in it must never replace the error.

At **compile time** the position comes from the statement or expression being compiled. `InternalCompileStatement` and `InternalCompileExpression` (`src/engine/DAE/Compiling/Compiler.cs`) each catch `CompilerException` on the way out and fill in the line, the position and the locator where the exception does not already carry them, so the innermost frame that knew a position wins.

## The source text

A position alone is useless to anyone who is not looking at the script, so an error also carries the text it came from: a compile error a window of the script round the failing line, a run-time error the operator or the program it is inside. How that text is found, cut and capped, and where each kind of error has it filled in, is on a page of its own: [how-an-error-is-reported/the-source-text.md](how-an-error-is-reported/the-source-text.md).

## Where the two are shown

The message carries the position. `RuntimeException.Message` appends `(<locator>@<line>:<position>)` to the base message where it has a line; a client that only ever prints the message therefore still shows where the error was.

`GetDetails()` carries the source, and is the single place it has to reach. Both exception types override it through `LocatedExceptionExtensions.AppendContext`, which **appends** `Source:` and the text to whatever details the exception already had rather than replacing them. Everything that shows details goes through `ExceptionUtility.DetailedDescription` (`src/engine/Base/ExceptionUtility.cs`), which walks the inner-exception chain innermost-first and prints each level's message with its details under a `---- Details ----` heading:

- the Windows client's exception dialog (`src/windows/Frontend.Client.Windows/Forms/ExceptionForm.cs`) and its error list (`ErrorListView.cs`);
- the development environment's own exception form (`src/windows/Dataphoria/DataphoriaException.cs`);
- the D4 operator `System.Diagnostics.GetDetailedErrorDescription`, which returns exactly that text, so a D4 script can read the source out of an error it caught;
- the server log (`Engine.LogError`) and the reason recorded against a library that failed to register (`LibraryUtility`).

Across the wire, `DataphorFaultUtility` (`src/engine/DAE/Contracts/`) copies `Context` off any `IContextException` into the fault's existing `Context` member — the one `RuntimeException` has always used, so the contract shape is unchanged — and puts it back on the rebuilt exception. Both routes a compile error reaches a client by are covered: as a thrown fault, and as the `Messages` of a plan descriptor, which `RemoteServerProcess` builds from `plan.Messages`. A `System.Error` *value* crosses through the same utility (`Streams/Conveyor.cs`), so it carries its source too. The fault's `Details` is the *field* rather than `GetDetails()`, so a round trip appends the source once and not twice.

Three kinds of error carry no source. A `SyntaxException` from the lexer or parser is not an `IContextException`, so a parse error still reports a position alone. An exception wrapped in a plain `DataphorException` — which copies `GetDetails()` into its own details field — flattens the source into its details and carries no `Context` of its own. And an error a D4 program raised itself with `raise` is such a `DataphorException`, of User severity: the message is the application's own.

## When the cleanup fails too

When work fails and the cleanup after it fails as well, the work's error is the one reported and the cleanup's is attached to it, so that `ExceptionUtility.DetailedDescription`, and with it everything listed above, shows both. The rule, the helpers in `Alphora.Dataphor` that every such site uses, and why the attachment does not cross the wire: [how-an-error-is-reported/when-cleanup-fails-too.md](how-an-error-is-reported/when-cleanup-fails-too.md).
