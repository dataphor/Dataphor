# How an error is reported

Where an error's position comes from, what source text it carries, and everything that shows the two. Part of the [Dataphor architecture](../architecture.md).

An error the engine raises is a `DataphorException` (`src/engine/Base/DataphorException.cs`) carrying a severity, an error code, a message, a *details* string and a server context (the .NET stack trace). Two of its subclasses say where the error was: `CompilerException` for the semantic analysis of a statement, and `RuntimeException` for the execution of a plan node. Both implement `ILocatorException` — a locator, a line and a line position — and, since 4.0, `IContextException`, one member holding the source text the error came from. Both interfaces are declared in `src/engine/DAE/DAEException.cs`.

## The position

A **locator** names a source text and a line and position at which that text starts. There are three kinds — `program:<guid>` for dynamic or ad-hoc execution, `doc:<Library>:<Document>` for a script run from a document, and `operator:<name><signature>` for an operator body — and [sessions-processes-plans.md](sessions-processes-plans.md) describes how each is assigned and how an operator's body lines are offset into it.

At **run time** the locator comes from the stack. `Program.GetLocation` (`src/engine/DAE/Runtime/Program.cs`) pairs the failing node's line with `Stack.CurrentLocator`, which walks the window list from the innermost window *outward* to the first window that carries a locator. The walk is not a nicety: four run-time windows are pushed with no locator at all — the comparison the compiler generates for two rows, for a compound scalar type, and for the two inclusion tests of a table comparison — because they are the implementation of a single operator and have no source text of their own to name. Reading the current window's locator directly dereferenced a null for those and replaced the error being reported with *Could not determine the current location for program &lt;guid&gt;*. `GetLocation` also catches everything and falls back to the program's own locator for the same reason: it is called to *place* an error, so a failure in it must never replace the error.

At **compile time** the position comes from the statement or expression being compiled. `InternalCompileStatement` and `InternalCompileExpression` (`src/engine/DAE/Compiling/Compiler.cs`) each catch `CompilerException` on the way out and fill in the line, the position and the locator where the exception does not already carry them, so the innermost frame that knew a position wins.

## The source text

A position alone is useless to anyone who is not looking at the script. Most of the D4 a running system compiles is text nobody is looking at: a statement an application built and passed to `Execute`, a library upgrade script, an operator the catalog re-emitted while loading it. So the error also carries the source.

`Plan.SourceContext` is the script currently being compiled, with the locator it sits in; `Compiler.Compile` pushes one for the duration of a compilation, inheriting the enclosing one where its caller gave none, and the stack lives on the plan (`src/engine/DAE/Compiling/Plan.cs`). `SourceUtility.CopyContext` (`src/engine/DAE/Debug/SourceUtility.cs`) cuts a **window** out of that script around a line: the failing line with up to `ContextLines` (2) either side, clamped to the script, each line prefixed with its 1-based number. Those numbers count from the start of the script the window was cut from, which is the line the error reports only while that script is not itself at an offset inside a locator's document; where it is, the error's line is the document's and the window's are the fragment's. A whole script would be unbounded and a machine-built statement can be one 50 KB line, so a line longer than `MaxContextLineLength` (500) is cut with an ellipsis and the whole window is capped at `MaxContextLength` (2,000) characters, cut on a line boundary. It takes `\r\n`, `\n` and a lone `\r` as line breaks, treats a position that does not agree with the text as something to survive rather than refuse — a line past the end clamps to the last line, and a line of -1, which is what an error with no position carries, shows the first window's worth — and is wrapped so that it cannot throw, returning null instead. There is no caret under the column: both clients show details in a proportional font, where a caret would line up with nothing.

A compile error's window is filled in two places, both on the error path and both while the line is still relative to the script:

- the two `catch (CompilerException)` blocks named above, beside the locator fill they already do;
- a pass over the plan's message list in `Compiler.Compile` (`CompilerMessages.SetContext`), because most compile errors never pass a catch — `Compile` collects them into `plan.Messages` and `Plan.CheckCompiled` throws the first one later, and a warning is added to the list directly.

That pass must run **before** `CompilerMessages.SetLocator`, which shifts every message's line into the locator's document; after it the line no longer indexes the script.

A run-time error's text is not a window but the node's own emitted statement: `RuntimeException.SetContext(PlanNode)` fills `Context` from `PlanNode.SafeEmitStatementAsString` for a node that has no line number, which is the case where there is no position to report instead.

Nothing on the success path builds either: both compile-time fill points are in a catch or in a pass that only touches a non-empty message list, and the window is cut from a string already in hand.

## Where the two are shown

The message carries the position. `RuntimeException.Message` appends `(<locator>@<line>:<position>)` to the base message where it has a line; a client that only ever prints the message therefore still shows where the error was.

`GetDetails()` carries the source, and is the single place it has to reach. Both exception types override it through `LocatedExceptionExtensions.AppendContext`, which **appends** `Source:` and the text to whatever details the exception already had rather than replacing them. Everything that shows details goes through `ExceptionUtility.DetailedDescription` (`src/engine/Base/ExceptionUtility.cs`), which walks the inner-exception chain innermost-first and prints each level's message with its details under a `---- Details ----` heading:

- the Windows client's exception dialog (`src/windows/Frontend.Client.Windows/Forms/ExceptionForm.cs`) and its error list (`ErrorListView.cs`);
- the development environment's own exception form (`src/windows/Dataphoria/DataphoriaException.cs`);
- the D4 operator `System.Diagnostics.GetDetailedErrorDescription`, which returns exactly that text, so a D4 script can read the source out of an error it caught;
- the server log (`Engine.LogError`) and the reason recorded against a library that failed to register (`LibraryUtility`).

Across the wire, `DataphorFaultUtility` (`src/engine/DAE/Contracts/`) copies `Context` off any `IContextException` into the fault's existing `Context` member — the one `RuntimeException` has always used, so the contract shape is unchanged — and puts it back on the rebuilt exception. Both routes a compile error reaches a client by are covered: as a thrown fault, and as the `Messages` of a plan descriptor, which `RemoteServerProcess` builds from `plan.Messages`. A `System.Error` *value* crosses through the same utility (`Streams/Conveyor.cs`), so it carries its source too. The fault's `Details` is the *field* rather than `GetDetails()`, so a round trip appends the source once and not twice.

Two kinds of error carry no source yet. A `SyntaxException` from the lexer or parser is not an `IContextException`, so a parse error still reports a position alone. And an exception wrapped in a plain `DataphorException` — which copies `GetDetails()` into its own details field — flattens the source into its details and carries no `Context` of its own.
