description: When the server reports a failure that came from the .NET runtime or a third-party component rather than from Dataphor itself, a client program is told only the outermost message and never the underlying cause, so an error report that could have said what actually went wrong says something vague instead.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/DAE/Contracts/DataphorFaultUtility.cs, src/engine/DAE/Streams/Conveyor.cs, tests/DAE.Server.Tests/ConveyorTest.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: The outermost message is still correct and is usually the one a person reads, so the change buys detail rather than correctness; and it makes every affected error report longer and sends one more layer of server-side stack trace to the client, which a maintainer may not want.
----
# An error's underlying cause is dropped on the way to a client

Everything the server sends a client about a failure goes through one description type, `DataphorFault`, built by `DataphorFaultUtility` in `src/engine/DAE/Contracts/DataphorFaultUtility.cs`. A failure is usually a chain: an outer error saying what the server was doing, with an inner error saying what actually went wrong, nested as deeply as the failure was. The description carries that chain, one level at a time, and a client rebuilds it.

Two methods in that file build the description from an exception that is **not** one of Dataphor's own - a .NET runtime exception, or one from a third-party component a host-implemented operator or a device called:

- `ExceptionToFault(Exception)` (around line 28)
- `ExceptionsToFaults(IEnumerable<Exception>)` (around line 83)

Both wrap such an exception in a Dataphor one before describing it, and the constructor they use, `DataphorException(Exception)`, copies the message but **not the inner exception**. So the description is built from a wrapper whose chain is one level long, and everything below the outermost message is gone before the description is written. A client sees the outer message and no cause at all.

## How it was measured (2026-11-30)

A temporary case on `ConveyorTest`, written and removed: an `InvalidOperationException("outer")` whose inner exception is a `DivideByZeroException`, written and read back through `ErrorConveyor` - which uses this same utility. The value came back with its message intact and its inner error null.

The same utility is what `DataphorService` runs every exception that escapes a service call through (`src/engine/Server/Service/DataphorService.cs`, about thirty call sites), and what `RemoteServerProcess` runs a plan's messages through, so the loss is on the raised-error path as well as on the error-value path. It is marked `unusual` rather than `normal-use` because the engine wraps most of what it raises in a Dataphor error of its own first, and a chain whose **outermost** exception is foreign is the case that loses anything: a foreign exception one level down is described correctly.

## What correct looks like

Every level of an exception chain reaches the client with the message it had on the server, whatever the exception types in it are. Nothing about the description type changes - `DataphorFault` already carries an inner description recursively, and the client already rebuilds a chain from it - so this is about what gets put into it.

The product has a constructor that does what is wanted, `DataphorException(Exception exception, Exception innerException)`, so the shape of the repair is small. The work that earns the ticket is the test: one generalized pass over a set of chain shapes - all-Dataphor, foreign outer, foreign inner, foreign at both ends, three levels deep - asserting that each level's message, and each Dataphor level's code and severity, survive a round trip through `ExceptionToFault` and `FaultToException`. That is what would catch this whole class rather than this one instance, and it is the reason to file the ticket rather than only change the constructor call.

## What a maintainer should weigh

- An affected error report gets longer, and every added level carries a `ServerContext` - the server-side stack trace - which the fault already sends for the levels it does describe. Clients display `CombinedMessages`, which joins the chain's messages with commas, so a longer chain is visible to a person.
- `NativeCLIFaultUtility` (`src/engine/Server/NativeCLI/`) has a different shape and is **not** part of this: its `ExceptionToFault` takes a `NativeCLIException` and casts each inner exception to one. Whether that cast can be reached was not investigated here; do not fold it in without evidence.
