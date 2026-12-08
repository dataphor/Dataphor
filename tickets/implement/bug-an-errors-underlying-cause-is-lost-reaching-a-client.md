description: When the server reports a failure that came from the .NET runtime or a third-party component rather than from Dataphor itself, a client program is told only the outermost message and never the underlying cause, so an error report that could have said what actually went wrong says something vague instead.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/DAE/Contracts/DataphorFaultUtility.cs, src/engine/Base/DataphorException.cs, src/engine/Server/Server/RemoteServerProcess.cs, tests/DAE.Server.Tests/ConveyorTest.cs, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md
difficulty: easy
repro: verified
----
# An error's underlying cause is dropped on the way to a client

Everything the server tells a client about a failure goes through one description type, `DataphorFault`, built by `DataphorFaultUtility` in `src/engine/DAE/Contracts/DataphorFaultUtility.cs`. A failure is usually a chain: an outer error saying what the server was doing, with an inner error saying what actually went wrong, nested as deeply as the failure was. The description carries that chain one level at a time, and a client rebuilds it.

Two methods in that file turn an exception that is **not** one of Dataphor's own - a .NET runtime exception, or one from a third-party component that a host-implemented operator or a device called - into a description. They wrap it in a Dataphor exception first:

- `ExceptionToFault(Exception)`, line 31
- `ExceptionsToFaults(IEnumerable<Exception>)`, line 94

Both use `new DataphorException(exception)`, and that constructor copies the message but **not** the inner exception. So the description is built from a wrapper whose chain is one level long, and everything below that level is gone before the description is written.

## The root cause is one expression, written twice

`src/engine/Base/DataphorException.cs` already has the constructor that does what is wanted - `DataphorException(Exception exception, Exception innerException)`, line 67, identical to the one-argument form except that it passes the inner exception to `System.Exception`'s base constructor. Both call sites should use it:

```csharp
dataphorException = new DataphorException(exception, exception.InnerException);
```

That is the whole repair. The recursive step in `ExceptionToFault(DataphorException)` (line 47) passes `exception.InnerException`, typed `Exception`, back into `ExceptionToFault(Exception)`, so once the wrapper keeps its inner exception every level below it is described by the same path, however the types in the chain are mixed.

## The loss is wider than the original report said

The fix ticket described this as affecting only a chain whose **outermost** exception is foreign, and said a foreign exception one level down "is described correctly". That is true of that level's own message and no more: a foreign level anywhere in the chain truncates everything **below** it, because that level is wrapped by the same code that drops the inner exception.

Measured 2026-12-08 with a temporary fixture over `ExceptionToFault` and `FaultToException`, since removed. Each line is the chain of type and message at every level, before and after a round trip:

```
before fix:
  in : [InvalidOperationException:outer][DivideByZeroException:inner]
  out: [DataphorException:outer]
  in : [DataphorException:top][InvalidOperationException:middle][DivideByZeroException:bottom]
  out: [DataphorException:top][DataphorException:middle]
  in : [DataphorException:top][DataphorException:middle][DataphorException:bottom]
  out: [DataphorException:top][DataphorException:middle][DataphorException:bottom]

with the two-line change above:
  out: [DataphorException:outer][DataphorException:inner]
  out: [DataphorException:top][DataphorException:middle][DataphorException:bottom]
  out: [DataphorException:top][DataphorException:middle][DataphorException:bottom]
```

So the all-Dataphor chain was already right, the two mixed shapes were not, and the change fixes both without touching the all-Dataphor one. A foreign level still comes back as a `DataphorException` reporting code 500000 and severity Application - that is existing behaviour, pinned by `ConveyorTest.AnErrorConveyorKeepsTheMessageOfAnExceptionThatIsNotADataphorException`, and this ticket does not change it.

## What the change reaches

- **Raised errors.** `DataphorService` (`src/engine/Server/Service/DataphorService.cs`) runs every exception that escapes a service call through `ExceptionToFault`, at about thirty call sites.
- **A plan's messages** - the compiler warnings a plan carries. `RemoteServerProcess` sends them through `ExceptionsToFaults` (lines 176 and 245) and `ClientPlan` rebuilds them with `FaultsToExceptions`; a warning wrapping a foreign exception loses its cause the same way.
- **Error values.** `ErrorConveyor` (`src/engine/DAE/Streams/Conveyor.cs`, line 543) writes a D4 `System.Error` value through the same utility, so the loss is on the value path too, in process as well as across a connection.

`ListenerFaultUtility` (`src/protocol/Common/Contracts/ListenerFaultUtility.cs`) walks the chain directly and has never had this defect. `NativeCLIFaultUtility` (`src/protocol/NativeCLI/NativeCLIFaultUtility.cs`) has a different shape - its `ExceptionToFault` takes a `NativeCLIException` and casts each inner exception to one - and is **not** part of this ticket; whether that cast can be reached was not investigated. Leave it alone.

## The test is what earns the ticket

One generalized pass over chain shapes, in a new fixture, rather than a case per instance: the defect is the *class* "a level is dropped when the types in the chain are mixed", and one shape-driven test catches it now and after any future edit to either direction of the translation.

Build the chain from a description of its levels, round trip it through `ExceptionToFault` then `FaultToException`, and walk source and result in lockstep asserting, at each level, the message; the code and the severity where the source level was a Dataphor exception, and code 500000 with severity Application where it was foreign; and that the result's chain is exactly as long as the source's, so neither a lost nor a gained level passes. Shapes to cover: one Dataphor level; three Dataphor levels; foreign outermost over a Dataphor inner; Dataphor outermost over a foreign inner; foreign over foreign; Dataphor over foreign over Dataphor; and foreign over Dataphor over foreign. Add one case for the list form, `ExceptionsToFaults` paired with `FaultsToExceptions`, over a short list of mixed chains - it is the second copy of the defect and costs one case.

The fixture belongs in `tests/DAE.Server.Tests` and needs no engine: `DataphorFaultUtility` is a static class over plain exceptions, which is the lowest layer that shows the behaviour. It is not a `ConveyorTest` case - that fixture is about what each conveyor does, and its two error cases stay as they are.

One shape is worth a thought and not worth a fight: a *typed* Dataphor level (`ServerException`, `RuntimeException`) under a foreign one, which exercises `FaultToException`'s switch on the class name across a wrapped level. Include it if the constructor is convenient - `BaseException(ErrorSeverity, int, string, string, string, DataphorException)` and its siblings take that six-argument form - and leave it out rather than contorting the case builder for it.

## Migration note

A client program can see this: the chain it rebuilds is longer, and `DataphorException.CombinedMessages`, which clients display, joins the chain's messages with commas, so a person sees more text. Each newly described level also carries its own `ServerContext` - the server-side stack trace - as the levels the fault already described always did.

The entry goes on `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md` (2,526 words of the 4,000 cap, measured 2026-12-08), which is the page for what a program that connects to a server contains. No public type or member changes, so the `Look for` cell names what a client program would contain if it is affected - `CombinedMessages`, and walking `InnerException` on a caught `DataphorException` - rather than anything renamed. The *What will have changed under you* chapter of `docs/migrating-to-4.0.md` already lists this page, so nothing there needs extending whichever form the cell takes.

No architecture page owns fault translation, and this ticket adds no architecture text.

## TODO

- Change both call sites in `src/engine/DAE/Contracts/DataphorFaultUtility.cs` to `new DataphorException(exception, exception.InnerException)`. The file has a UTF-8 byte-order mark, tabs and CRLF endings - keep all three.
- Add the new chain-shape fixture under `tests/DAE.Server.Tests`, as described above.
- Add the migration-notes entry to `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md`, then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`) and run the targeted set: the new fixture, plus `ConveyorTest`, `ErrorValueClientTest` and `CoreWcfProtocolTest`, which are the existing tests over the files changed - `dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~ConveyorTest|FullyQualifiedName~ErrorValueClientTest|FullyQualifiedName~CoreWcfProtocolTest"`, adjusting the first name to whatever the fixture is called. Name the filter used in the handoff.
