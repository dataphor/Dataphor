description: An error value can now be sent from the server to a client program, so the development environment's three windows for a stopped program and the device reconciliation report have something to show. Review the change that made the error travel as a fault rather than as a serialized object.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/DAE/Streams/Conveyor.cs, src/engine/DAE/Schema/DataTypes.d4, tests/DAE.Server.Tests/ErrorValueClientTest.cs, tests/DAE.Server.Tests/ConveyorTest.cs, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs, tests/goldens/reference/system-library/types/System.Error.d4, docs/migration-notes.md, docs/developers-guide/d4-catalog.md
----
# Review: an error value is conveyed as a fault

## What changed

The D4 scalar type `System.Error` holds a .NET exception. It was declared with the general-purpose object serializer (BOP) as its conveyor - the class that turns a value into the bytes it is stored and sent as - and BOP cannot represent an exception, so reading an error value worked inside the server and failed in every client program. The type is now declared with a new conveyor that writes the error information as `DataphorFault`, the exception description the product already uses for its network layer.

- **`src/engine/DAE/Streams/Conveyor.cs`** - new class `ErrorConveyor`, beside the others: streaming, `Write` through `DataphorFaultUtility.ExceptionToFault` and a `DataContractSerializer`, `Read` the inverse through `FaultToException`. `DataphorFault` is in the same assembly, so no new reference and no new package; `DataContractSerializer` is in the shared framework. Registration is automatic - `DAERegister.GetClasses()` registers every `Conveyor` subclass in the assembly as `System.<name>` - so the class name `System.ErrorConveyor` needed no code of its own.
- **`src/engine/DAE/Schema/DataTypes.d4`** - `System.Error` names `System.ErrorConveyor` where it named `System.BOPObjectConveyor`. One line; the type's representations are untouched.
- **`src/engine/DAE/Streams/Conveyor.cs`**, `BOPObjectConveyor.Read` - a `NOTE:` tripwire (see *Tripwires* below).
- **`tests/goldens/reference/system-library/types/System.Error.d4`** - regenerated; one line moved, the conveyor class name. Nothing else in the golden tree or under `docs/reference/` moved, which was read off `git status` after the update run.
- **`tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs`** - the `CopyScriptShape` difference family claimed "DataTypes.d4 is byte-identical to 418a5d45", which this change makes false; the remark now says what the one line is. The `types/System.Error.md#Type Declaration` entry keeps its `PreThreeOne` verdict and gains a second family, `ConveyorClassChangedByThePort`, with a comment saying why the published page (which says `System.ObjectConveyor`) disagreed before this change and still does. **Judgment call for the reviewer:** the verdict `Changed` is also defensible now, since the port did change that block; `PreThreeOne` was kept because the *disagreement with the page* predates the port and the page is not being updated to the generated text, which is what `Changed` says happens.
- **`docs/migration-notes.md`** - one entry under *D4, catalog and libraries*.
- **`docs/developers-guide/d4-catalog.md`** - the hand-maintained conveyor table said `System.ObjectConveyor` for `System.Error` **and** for `System.Binary`; no such class exists. Both rows corrected (`System.ErrorConveyor`, `System.BinaryConveyor`), the second being a pre-existing inaccuracy in the same two-row span. No test reads that table - the only reference to the page in the suite is a link target.

## What to test, and what it should say

**A client and the engine must agree about an error value.** Three shapes, all in `tests/DAE.Server.Tests/ErrorValueClientTest.cs`, which stands the shipped client stack up in the test process over the engine:

- `Error('boom')` evaluated - message `boom`, severity `User`, code 500000, no inner error.
- an error value in a table column, read through a cursor on each side.
- a caught host error (`1 div LZero`), whose **inner** error is a bare framework exception - the ordinary case, since `TryExceptNode` assigns whatever it caught to the error variable.

Each asks the same question through `ClientProcess` and through `EngineProcess` and asserts the two agree, then names what it expects, so that both sides being broken the same way cannot pass.

**The conveyor itself.** `ConveyorTest.AnErrorConveyorRoundTripsAnErrorAndItsInnerError` and `...KeepsTheMessageOfAnExceptionThatIsNotADataphorException`.

**Confirmed the reproduction is real.** With `DataTypes.d4` put back to `System.BOPObjectConveyor` and the solution rebuilt, all three client-stack cases fail with exactly the reported error - `Unable to construct for type (Alphora.Dataphor.DataphorException).` out of `BOPObjectConveyor.Read`, reached from `LocalCursor.Next` and from the client's value materialization. Restored afterwards.

## Tests added

| Test | What it verifies |
|---|---|
| `ConveyorTest.AnErrorConveyorRoundTripsAnErrorAndItsInnerError` | Severity, code, message and the inner error's own severity, code and message survive a write-then-read, and the chain gains no level it did not have |
| `ConveyorTest.AnErrorConveyorKeepsTheMessageOfAnExceptionThatIsNotADataphorException` | An exception type that is not a `DataphorException` keeps its real message and reports severity `Application` and code 500000 - the half of the defect that failed silently, because such a type round-tripped through BOP with a fabricated message and no error at all |
| `ErrorValueClientTest.TestTheClientReadsAnEvaluatedErrorValue` | The client and the engine say the same thing about an evaluated error value |
| `ErrorValueClientTest.TestTheClientReadsAnErrorValueFromACursor` | The same for an error value in a column, read through a cursor |
| `ErrorValueClientTest.TestTheClientReadsTheInnerErrorOfACaughtHostError` | The same for a caught host error, and that the inner error reaches the client at all |

## Tests run

Built first (`dotnet build Dataphor.slnx`, 0 errors). Then, by filter:

- `Name=ErrorValueClientTest` (3 cases) and `Name~AnErrorConveyor` (2) - the new tests.
- `Name=ReferenceSignatureGoldenTest|Name=ParserRoundTripCorpusTest|Name=RemoteValidateTest|Name=ErrorValueClientTest|Name=ConveyorTest|Name=JSONObjectConveyorTest` - the regenerated golden, the corpus pass that parses it, the other fixture on this client stack (so that a change to the stack's setup shows up), and both conveyor fixtures: 755 discovered, 736 passed, 19 skipped (the database-server-gated cases).
- `Name=DebugBreakpoints|Name=DebugStepping|Name=DebugLibrary|Name=LanguageConstructs|Name=StreamBackedRepresentationWriteTest` - the coverage scripts that produce and read error values, and the physical-representation fixture: 16 passed.

No coverage-manifest entry was flipped. No coverage script declares a column of type `Error`, which was checked by grep over `tests/libraries/`; every `Error` in them is an `on E : Error do` handler, where the value stays native and no conveyor runs. `dotnet test Dataphor.slnx` was not run as one command - CI runs the full suite.

## Known gaps, honestly

- **An error whose outermost exception is foreign still loses its cause.** `DataphorFaultUtility.ExceptionToFault(Exception)` wraps such an exception with the `DataphorException(Exception)` constructor, which does not carry the inner exception, so everything below the outer message is dropped before the description is written. Measured with a temporary case (written, run, removed) on an `InvalidOperationException("outer", new DivideByZeroException())`. This is pre-existing and is on the raised-error path too, not something this change introduced - BOP delivered nothing at all - and the repair changes what every client sees for every affected raised error, so it is filed rather than folded in: `tickets/backlog/bug-an-errors-underlying-cause-is-lost-reaching-a-client.md`. The `1 div 0` case above is unaffected, because there the outermost exception *is* a Dataphor one and the one foreign level below it is described correctly. `ErrorConveyor`'s remarks name the limitation.
- **The reviewer's judgment is wanted on the difference-table verdict**, as noted above.
- **Not driven through the user interface.** The ticket read the swallow-site question off the call sites and settled it (`ScriptExecutionUtility.ResultsFromCursor` reports the error beside the partial result, deliberately; `DebugProcessesView` and `Debugger.DebuggerThread` append it to the warnings pane). A hand pass through the development environment's windows for a stopped program would confirm the user-visible half; if one is done and an error turns out to reach nobody, that is a new finding, not this one.
- **Size.** An error value is bigger than it was - 946 bytes measured for a two-level error against BOP's roughly 200. Recorded in the migration note. Not a tripwire comment at the site: the conveyor's remarks carry the number already.
- **An error value whose column is not the last in a row.** `ScalarValue.ReadFromPhysical` hands a streaming conveyor a stream spanning the rest of the row's buffer, with a standing `NOTE:` there saying that every caller today passes a buffer ending with the value. An XML reader stops at the root element's end, so this conveyor is safe either way; `ErrorConveyor.Read` says so in a comment, which is the other half of that existing note.

## Tripwires parked

- `BOPObjectConveyor.Read` discards `Deserializer.Errors`, so a BOP read that half-succeeded would return a value with members missing and no complaint. Dormant: the three D4 types left on that conveyor (`Schema.LibraryReference`, `Schema.FileReference`, `Schema.Library`) each round trip with that list empty. Parked as a `NOTE:` at the site, naming what to do if a fourth type is declared with it or one of the three gains a read-only or nested-immutable member.
