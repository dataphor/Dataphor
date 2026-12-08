description: When the server reported a failure that came from the .NET runtime or a third-party component rather than from Dataphor itself, a client program was told only the outermost message and never the underlying cause; it is now told the whole chain.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/DAE/Contracts/DataphorFaultUtility.cs, tests/DAE.Server.Tests/DataphorFaultChainTest.cs, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
----
# An error's underlying cause reaches a client again

## What changed

Two call sites in `src/engine/DAE/Contracts/DataphorFaultUtility.cs` wrapped an exception that is not one of Dataphor's own - a .NET runtime exception, or one from a third-party component a host-implemented operator or a device called - in `new DataphorException(exception)`, whose constructor copies the message but not the inner exception. Everything below that level was gone before the fault description was written. Both now use the existing two-argument form:

```csharp
dataphorException = new DataphorException(exception, exception.InnerException);
```

- line 31, in `ExceptionToFault(Exception)` - the path every raised error takes (`DataphorService` runs every exception escaping a service call through it, at about thirty sites) and the path a D4 `System.Error` value takes through `ErrorConveyor`.
- line 94, in `ExceptionsToFaults(IEnumerable<Exception>)` - the path a plan's compiler warnings take, sent by `RemoteServerProcess` and rebuilt by `ClientPlan`.

Nothing else in the file changed, and no behaviour other than chain length changed: a foreign level still comes back as a `DataphorException` reporting code 500000 and severity `Application`, which is what `ConveyorTest.AnErrorConveyorKeepsTheMessageOfAnExceptionThatIsNotADataphorException` pins. `ListenerFaultUtility` never had the defect; `NativeCLIFaultUtility` has a different shape and was deliberately left alone, as the implement ticket said.

## Test added

| Test | What it verifies |
|---|---|
| `tests/DAE.Server.Tests/DataphorFaultChainTest.ARoundTripKeepsEveryLevelOfAChain` | Eight chain shapes, each built from a description of its levels, round tripped through `ExceptionToFault` then `FaultToException`, walked in lockstep with the source: every level's message; code and severity (its own for a Dataphor level, 500000/`Application` for a foreign one); the class name; and that the result's chain is exactly as long as the source's, so neither a lost nor a gained level passes. Shapes: one Dataphor level; three Dataphor levels; foreign over Dataphor; Dataphor over foreign; foreign over foreign; Dataphor over foreign over Dataphor; foreign over Dataphor over foreign; and foreign over a typed `ServerException` inner, which drives `FaultToException`'s switch on the class name across a wrapped level. |
| `tests/DAE.Server.Tests/DataphorFaultChainTest.ARoundTripOfAListKeepsEveryLevelOfEveryChain` | The list form - `ExceptionsToFaults` paired with `FaultsToExceptions` - over three mixed chains, asserting the list's length and then each chain level for level. It is the second copy of the same wrapping and costs one case. |

One shape-driven test rather than a case per instance, because the defect is the class "a level is dropped when the types in the chain are mixed". The fixture needs no engine: `DataphorFaultUtility` is a static class over plain exceptions.

**The test was confirmed to catch the defect.** With the two-line change reverted and everything else in place, 6 of the fixture's 9 cases fail and 3 pass - the three whose chains lose nothing (one Dataphor level, three Dataphor levels, and Dataphor over a foreign *innermost* level, which has nothing below it to drop). That matches the measurement in the implement ticket. The fix was restored and the suite re-run green before handoff.

## How to see it by hand

Build a chain and round trip it:

```csharp
var source = new InvalidOperationException("outer", new DivideByZeroException("inner"));
var result = DataphorFaultUtility.FaultToException(DataphorFaultUtility.ExceptionToFault(source));
// before: result.Message == "outer", result.InnerException == null
// after:  result.InnerException.Message == "inner"
```

End to end, the visible effect is on `DataphorException.CombinedMessages`, which clients display: it joins the chain's messages with commas, so a person now sees the cause text as well as the outer text.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors (204 warnings, all pre-existing).

Targeted tests, the filter named in the implement ticket:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~ConveyorTest|FullyQualifiedName~ErrorValueClientTest|FullyQualifiedName~CoreWcfProtocolTest"
```

56 passed, 0 failed, 0 skipped. No pre-existing failures surfaced.

Documentation checks: `python tools/docs-migration-notes/check_notes.py` - 258 entries on 19 pages, 0 errors; `python tools/docs-size-check/check_size.py` - 43 files, 0 over the limit.

## Migration note

One entry appended to `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md`, with its `pages.tsv` line (key `e7e848cca500`). The `Look for` cell names `CombinedMessages`, `InnerException` and `ServerContext` - no public type or member changed, so what an affected client program contains is what it reads off a caught exception. No architecture page owns fault translation and none was edited.

## For review

- Worth a second read: whether the `Look for` cell's three terms are the right grep list for a client program, and whether the new entry's prose is longer than it needs to be - the page sits at well under its 4,000-word cap, but the entry is on the long side.
- The fixture asserts message, code, severity, class name and chain length, and deliberately does **not** assert `Details` or `ServerContext` per level. `ServerContext` is the source exception's `StackTrace`, which is null for an exception that was never thrown, so asserting it would need thrown exceptions and would pin little; `Details` is only ever non-null for a Dataphor source level and carries no chain information. Say so if you disagree.
- `NativeCLIFaultUtility.ExceptionToFault` casts each inner exception to `NativeCLIException` and was left untouched by instruction. Whether that cast can be reached is still uninvestigated - it is not a finding from this ticket, just an open question the implement ticket also flagged.
- No tripwires were parked in code by this ticket.
