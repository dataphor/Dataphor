description: When an error happens on the server and is shown on a client connected over the network, the part of the error report labelled "Server Context" usually shows where the client received the error rather than where on the server it happened, so the one diagnostic meant to locate a server fault points at the wrong machine.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Contracts/DataphorFaultUtility.cs, src/engine/Base/DataphorException.cs, src/engine/Server/Service/DataphorService.cs, src/engine/Server/NativeCLI/NativeCLIUtility.cs, src/engine/DAE/Streams/Conveyor.cs, docs/architecture/how-an-error-is-reported.md
repro: static
severity: cosmetic
likelihood: normal-use
tradeoffs: Sending the server's stack with every error discloses server internals to every client and makes every fault, and every stored error value, larger; a maintainer may prefer to stop labelling the client's stack as the server's rather than send the server's.
----
**Gardener, 2026-12-24:** In the 4.0 release cut. Which way to fix it is settled: take the arm that discloses nothing new - never present the client's stack as the server's, and do not start sending the server's stack to clients.

Found by the implement stage of `debt-engine-api-calls-reset-the-stack-of-the-error-they-pass-on`, which made the engine keep an error's stack from the fault to the API entry point. That stack now reaches the server log and an in-process client intact, but not a remote client.

## What happens

An error's *server context* is meant to be the server's .NET stack trace: `DataphorException.GetServerContext()` (`src/engine/Base/DataphorException.cs`) returns the `ServerContext` field when a copy constructor filled it, and otherwise the exception's own `StackTrace`. `ExceptionUtility.DetailedDescription` prints it under `---- Server Context ----`, which is what the Windows client's exception dialog and Dataphoria show.

`DataphorFaultUtility.ExceptionToFault` (`src/engine/DAE/Contracts/DataphorFaultUtility.cs`), which `DataphorService` uses to build every fault it sends, copies `exception.ServerContext` - the **field** - into the fault, not `GetServerContext()`. The field is set only when an exception is copied: by `DataphorException(Exception, ...)` (for a foreign exception, at `RemoteServer.EnsureRemotableException` or in `ExceptionToFault` itself) or when a fault is rebuilt. An error the engine raises as a `DataphorException` in the first place - nearly every error, including every `RuntimeException` and every D4 `raise` - has the field null, so the fault carries no server context. The client rebuilds the exception with a null field and throws it; `GetServerContext()` then falls back to the **client's** stack trace, which the dialog prints under the heading `Server Context`.

The native CLI path does not have the gap: `NativeCLIUtility.WrapException` (`src/engine/Server/NativeCLI/NativeCLIUtility.cs`) builds its fault from `dataphorException.GetServerContext()`.

`repro: static` - read from the code, not run. What would confirm it: over `OutOfProcessProtocolTest`'s child server, execute `raise Error('boom');` through the shipped client stack and read the caught exception's `GetServerContext()`; it should name no server frame (`RaiseNode`, `PlanNode`, `ServerStatementPlan`) today.

## What should hold

The text under `Server Context` on a remote client is the server's stack for the error, or nothing - never the client's own stack presented as the server's.

## Things the fix has to weigh

- **Which way to fix it.** Sending `GetServerContext()` in the fault matches what the 3.x design evidently meant (the field's name, the copy constructor capturing `StackTrace` into it, the native CLI path) and what a foreign exception already gets. The alternative is to send nothing and stop `GetServerContext()` presenting a client-side stack as the server's. The first is what the dialog's heading promises; the second sends less.
- **Disclosure and size.** The server's frames would reach every client; the install image ships no `.pdb` files, so no source paths, but frame names do. The trace runs through every plan node to the fault, bounded by `MaxCallDepth` (default 100); the message limit is `int.MaxValue`, so it cannot fail to send, but see the `NOTE:` at `ExceptionUtility.RethrowIfUnchanged` about capping it where it is shown.
- **Stored error values.** `Conveyor.cs` serializes a `System.Error` value through the same `ExceptionToFault`, so the choice also decides whether a stored error value carries a stack.
- **No double copy.** A fault rebuilt into an exception has the field set, so passing it on through a second server (a server link) sends the original server's context and not the relay's; keep that.
- The wire contract's shape is unchanged either way: `DataphorFault.ServerContext` already exists.
