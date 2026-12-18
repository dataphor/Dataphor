description: When D4 code fails to parse, the error gives a line, a column and the token it tripped on, but not the code itself - which tells a user nothing when the code is something their program built rather than something they typed.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Language/SyntaxException.cs, src/engine/DAE/Server/ServerScript.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs
tradeoffs: A parse error already names the token it stopped on, which is often enough to find the problem in a script the user wrote; the whole of the gain is for generated text, and a maintainer may reasonably wait until someone reports hitting it.
----
## Why

`feat-errors-carry-the-source-they-came-from` and its two prerequisite tickets gave compile errors and run-time errors the source text they came from, reached through a shared `IContextException` and `SourceUtility.CopyContext`. Parse errors were deliberately left out of that pass, and they have the same problem: a statement a program built for itself, or an operator body reloaded from the catalog, can fail to parse at a position in text nobody has in front of them.

## What is missing

`SyntaxException` (`src/engine/DAE/Language/SyntaxException.cs`) carries `Line`, `LinePos`, `Token` and `TokenType`, and no source text. The text is in hand at every place one is raised - `ServerScript`'s constructor holds the script, `ServerProcess.ParseStatement`/`ParseExpression` hold the string, and `ServerCatalogDeviceSession.LoadPersistentObject` holds the stored script - and `DataphorFault` already has the `Context` member the other two exception types travel in, so nothing on the wire would have to change.

Parse errors also reach a plan's message list (`ParserMessages` merged into `plan.Messages`), where the pass that fills the other exception types' context already runs and skips them for want of the interface.

## What it would take

Declare `IContextException` on `SyntaxException`, fill it where a parse error is raised from text the caller holds, and let the existing fault plumbing and the existing `GetDetails` block carry it. The mechanism is built; this is its third user.

## Expected behaviour

A parse failure in text the user never submitted - a statement built at run time, an operator body loaded from the catalog store - shows the lines around the failing position, numbered, the way a compile error does. A parse failure in a script the user submitted shows the same thing, which is harmless and consistent.
