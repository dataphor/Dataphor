description: When the server reported a failure that came from the .NET runtime or a third-party component rather than from Dataphor itself, a client program was told only the outermost message and never the underlying cause; it is now told the whole chain.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/DAE/Contracts/DataphorFaultUtility.cs, src/engine/Server/Service/DataphorService.cs, src/protocol/NativeCLI/NativeCLIFaultUtility.cs, tests/DAE.Server.Tests/DataphorFaultChainTest.cs, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md, tools/docs-migration-notes/pages.tsv
----
# An error's underlying cause reaches a client again

## What the fix is

A failure crosses from server to client as a `DataphorFault`, one fault per level of the exception chain, built by `DataphorFaultUtility`. A level that is not one of Dataphor's own exceptions - a .NET runtime exception, or one from a third-party component that a host-implemented operator or a device called - has to be wrapped in a `DataphorException` before it can be described, and the wrap was done with `new DataphorException(exception)`, whose constructor copies the message but not the inner exception. Everything below a foreign level was therefore gone before the fault was written: a chain whose outermost level was foreign arrived one level long, and a foreign level further down truncated the chain there.

Three call sites did that wrap. All three now keep the inner exception, so a chain arrives as long as it left:

| Site | The path it serves |
|---|---|
| `DataphorFaultUtility.ExceptionToFault(Exception)` | every exception escaping a service call (`DataphorService` runs about thirty catch blocks through it) and a D4 `System.Error` value through `ErrorConveyor`; also the recursion that walks a chain's inner levels |
| `DataphorFaultUtility.ExceptionsToFaults(IEnumerable<Exception>)` | the compiler messages a prepared plan carries, sent by `RemoteServerProcess` and rebuilt by `ClientPlan` |
| `DataphorService.PrepareScript` | the compiler messages a prepared *script* carries - found during review (see below) |

The first two use the existing two-argument constructor, `new DataphorException(exception, exception.InnerException)`. The third had hand-inlined the same wrap - a ternary that asks whether the exception is a `DataphorException` and constructs one if it is not - which is exactly what the `ExceptionToFault(Exception)` overload already does, so it now just calls that overload and inherits the fix.

No behaviour other than chain length changed. A foreign level still comes back as a `DataphorException` reporting code 500000 and severity `Application` rather than its own type, which is what `ConveyorTest.AnErrorConveyorKeepsTheMessageOfAnExceptionThatIsNotADataphorException` pins.

## How to see it

```csharp
var source = new InvalidOperationException("outer", new DivideByZeroException("inner"));
var result = DataphorFaultUtility.FaultToException(DataphorFaultUtility.ExceptionToFault(source));
// before: result.Message == "outer", result.InnerException == null
// after:  result.InnerException.Message == "inner"
```

End to end the visible effect is on `DataphorException.CombinedMessages`, which clients display and which joins a chain's messages with commas: a person now sees the cause text as well as the outer text.

## Test

`tests/DAE.Server.Tests/DataphorFaultChainTest` - one shape-driven test over eight chain shapes (one Dataphor level; three Dataphor levels; foreign over Dataphor; Dataphor over foreign; foreign over foreign; Dataphor over foreign over Dataphor; foreign over Dataphor over foreign; and foreign over a typed `ServerException` inner, which drives the switch on the class name in `FaultToException` across a wrapped level), each round tripped through `ExceptionToFault` then `FaultToException` and walked in lockstep with the source: every level's message, code, severity and class name, plus that the chain is exactly as long as the source's, so neither a lost nor a gained level passes. A second case does the list form (`ExceptionsToFaults` paired with `FaultsToExceptions`) over three mixed chains. The fixture needs no engine: the utility is a static class over plain exceptions, the lowest layer that shows the behaviour.

The implement stage confirmed the test catches the defect: with the two-line change reverted, 6 of the 9 cases fail and the 3 whose chains lose nothing pass.

## Review findings

The implement-stage diff is `ticket(implement): bug-an-errors-underlying-cause-is-lost-reaching-a-client`.

**Minor, fixed in this pass.**

- **A third site had the same defect.** `DataphorService.PrepareScript` (`src/engine/Server/Service/DataphorService.cs`, the script-messages loop) had hand-inlined the wrap the implement stage fixed in the utility, so a prepared script's compiler messages still lost their chain. Fixed by deleting the inlined copy and calling `DataphorFaultUtility.ExceptionToFault(exception)`, which is both the fix and the DRY correction - the overload's whole body is that ternary. No new test: the behaviour is the overload's, already pinned by the fixture, and what remains at the site is wiring. A sweep for the idiom over `src/` and `libraries/` (grep for the one-argument construction and for the ternary spelling) now returns nothing, so the class is closed, not just this instance.
- **The migration note's enumeration of reached paths was incomplete** once the third site was fixed: it said "the compiler warnings a plan carries" and now says "a plan or a prepared script". The `pages.tsv` key for the entry was updated accordingly (from `e7e848cca500` to `ccfc00521527`), which is what `check_notes.py` asks for when an entry's text changes.

**Tripwire parked.**

- `NativeCLIFaultUtility.ExceptionToFault` casts each inner exception to `NativeCLIException`, which the implement stage flagged as an uninvestigated open question. Investigated: the cast is safe by construction - the only three sites that build a `NativeCLIException` are `NativeCLIUtility.WrapException` (twice) and `NativeCLIFaultUtility.FaultToException`, and all three put another `NativeCLIException` in the inner position, so no reachable path hands the cast a foreign inner. That is a property of today's call sites rather than of the type, so it is recorded as a `NOTE:` at the cast rather than changed or filed.

**Checked and found clean.**

- `ListenerFaultUtility` builds its chain with a plain recursion over `InnerException` and never wrapped, so it never had the defect - confirmed by reading it, as the implement stage claimed.
- `NativeCLIUtility.WrapException` recurses into `InnerException` on both its branches; the native CLI path loses no level. It has a different fault shape and was deliberately out of scope.
- The recursion in `ExceptionToFault(DataphorException)` dispatches the inner exception back through the `Exception` overload (the inner's static type is `Exception`), which is what carries the fix down a chain rather than only applying it at the root. Verified by the mixed shapes in the fixture, not only by reading.
- The two questions the implement stage asked review to second-guess: the `Look for` cell's three terms (`CombinedMessages`, `InnerException`, `ServerContext`) are all real CLR member names an affected program reads off a caught exception, which is the right kind of term for a change that alters no public surface - kept as they are; and the entry's length, measured at 190 words against the page's other 17 entries, four of which are 190-220 words, is in range - no trim.
- The decision not to assert `Details` or `ServerContext` per level stands, for the reasons the implement stage gave: `ServerContext` is the source exception's stack trace, null for an exception that was never thrown, and `Details` is non-null only for a Dataphor source level and carries no chain information.
- Source hygiene: the diff is four changed lines plus a 223-line test fixture that is a shape table and its assertions; no file grew past anything, and the comments in it say why the shapes are what they are rather than narrating statements. CRLF line endings, tabs and byte-order marks preserved in all three edited `.cs` files.
- No architecture page owns fault translation, so none was edited - the subject is a client-visible behaviour, which the migration notes cover.

**Nothing filed as a ticket.** The one real finding resolved at its site in this pass, and the one conditional concern is a tripwire by the rules. No finding needed an invariant, a type change or a generalized test beyond the shape-driven fixture already added, which is itself the class-level test for "a level is dropped when the types in the chain are mixed".

## Migration note

One entry on `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md`, with its `pages.tsv` line (key `ccfc00521527`). The `Look for` cell names `CombinedMessages`, `InnerException` and `ServerContext` - no public type or member changed, so what an affected client program contains is what it reads off a caught exception.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, 204 warnings (the same count as before the change; all pre-existing).

Tests, one ring wider than the implement stage's set, run once:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~ConveyorTest|FullyQualifiedName~ErrorValueClientTest|FullyQualifiedName~CoreWcfProtocolTest|FullyQualifiedName~OutOfProcessProtocolTest|FullyQualifiedName~ContractParityTest|FullyQualifiedName~ErrorLocationTest|FullyQualifiedName~ServiceUtilityTest"
```

70 passed, 0 failed, 0 skipped, 46 s. The four fixtures the implement stage ran, plus the ones a regression in this diff would show up in: the out-of-process protocol and contract-parity fixtures, because the `DataphorService` fix is on the WCF service path, and the error-location fixture, because it is the other reader of what the server says about a failure. No pre-existing failures surfaced.

Documentation checks: `python tools/docs-migration-notes/check_notes.py` - 258 entries on 19 pages, 0 errors; `python tools/docs-size-check/check_size.py` - 43 files, 0 over the limit.
