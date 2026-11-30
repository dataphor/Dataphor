description: An error value cannot be sent from the server to a program that connects to it, so anything that reports an error as data — the development environment's three windows for a stopped program, and reconciling a database device — comes back empty instead. Send errors in a form that survives the trip.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/DAE/Streams/Conveyor.cs, src/engine/DAE/Schema/DataTypes.d4, src/engine/DAE/Contracts/DataphorFault.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs, tests/DAE.Server.Tests/ClientStackTestFixture.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, tests/goldens/reference/system-library/types/System.Error.d4, docs/migration-notes.md
repro: verified
difficulty: medium
----
# Convey an error value as a fault rather than as a serialized object

The D4 scalar type `System.Error` holds a .NET exception. Reading one works inside the server and fails in every client program, because the type is declared with the general-purpose object serializer (BOP) as its conveyor and **BOP cannot represent an exception at all**. The fix is to stop sending the exception object and send the error information instead, through the exception representation the product already owns for its network layer.

## What was measured (2026-11-30, at the client-stack layer)

Reproduced in a throwaway fixture on `ClientStackTestFixture` (written, run, removed — the real test is this ticket's to write), which stands the shipped client stack up in the test process over the engine. Two shapes, both one statement:

```
process.Evaluate("Error('boom')", null)                       // engine: "boom"   client: BOPException "Unable to construct for type (Alphora.Dataphor.DataphorException)."
create table ErrTbl { ID : Integer, E : Error, key { ID } };  // engine cursor: 1 row, message "boom"
insert table { row { 1 ID, Error('boom') E } } into ErrTbl;   // client cursor: the same BOPException out of Next()
select ErrTbl
```

Whole fixture, both cases: 10 s. No socket, no host, no port — this is the lowest layer at which a value is conveyed, so it is where the reproduction belongs.

## Why BOP cannot carry an exception, exactly

Measured with a small program over the built `Alphora.Dataphor` assembly, serializing exceptions through `BOP.Serializer` and reading them back through `BOP.Deserializer`:

- What the serializer writes for `new DataphorException(ErrorSeverity.User, 500000, "boom")` is `code`, `details`, `helplink`, `hresult`, `servercontext`, `severity`, `source` — **and no message and no inner error**. `Exception.Message` and `Exception.InnerException` are read-only properties, and BOP publishes a read-only value as `PublishMethod.None`.
- Reading it back throws, because `Activator.CreateInstance(type, new object[] { })` needs a parameterless constructor and `DataphorException` has none (`Deserializer.ReadObject`, `src/engine/Base/BOP/Deserializer.cs`).
- **An exception type that *does* have a parameterless constructor is worse, not better.** `new Exception("plain")` round-trips silently into an exception whose message is *"Exception of type 'System.Exception' was thrown."* No throw, no error in `Deserializer.Errors` — just the wrong message. So "make it constructible" on its own converts a hard failure into a silent wrong answer.
- The attribute mechanism BOP has for immutable objects *does* work, and would carry message, code and severity: with `[PublishDefaultConstructor]` naming a constructor whose parameters carry `[PublishSource("Message")]`, `[PublishSource("Code")]` and `[PublishSource("Severity")]`, a stand-in class round-tripped all three (the serializer then publishes a read-only value because it is a constructor source). **It still cannot carry the inner error**, which is a read-only reference, and BOP's only routes for a nested object are a name reference or an inlined member-by-member write — neither of which can build an immutable nested exception.
- The inner error is not a corner case. `try var LX := 1 div 0; except on LE : Error do ... end` puts into the error variable a `DataphorException` reading *"Attempted to divide by zero."* **whose inner exception is a `System.DivideByZeroException`** — a bare framework exception, in the ordinary case. `TryExceptNode` (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:756`) assigns *any* caught exception to the error variable ("if this is a host exception, set the error variable"), and the debugger reads the same variable (`src/engine/DAE/Debug/Debugger.cs:417`), so a `System.Error` can hold an exception of any type, at any depth.

So the two shapes the fix ticket offered are not equal. Making `DataphorException` constructible fixes the throw and leaves the inner chain silently empty and any foreign exception type silently mis-messaged. Conveying the error information fixes all three.

## The shape to build

The product already has a full-fidelity exception representation, and it exists for exactly this purpose: `DataphorFault` and `DataphorFaultUtility` in `src/engine/DAE/Contracts/`, which is how an exception crosses the WCF boundary today. It carries the class name, code, severity, message, details, server context and the inner fault recursively, plus the located-exception extras (line, position, locator, token, statement). It is in the **same assembly** as `src/engine/DAE/Streams/Conveyor.cs`, so a conveyor can use it with no new reference.

Measured round trip through `DataContractSerializer` (the serializer the WCF layer already uses for this type, in the shared framework — no package):

- `DataphorException(User, 500000, "boom", inner: DataphorException(System, 12345, "inner boom"))` → 946 bytes of XML → back as a `DataphorException`, message `boom`, code 500000, severity User, with its inner error's message, code and severity intact.
- `InvalidOperationException("nope")` → back as a `DataphorException`, message `nope`, code 500000 (`ApplicationError`), severity Application — which is exactly what a client already sees when such an exception is *thrown* across the wire, so the client's view of an error value and of a raised error become the same thing.

**Recommended: a new conveyor class rather than a change to `BOPObjectConveyor`.** Add `ErrorConveyor` beside the others in `src/engine/DAE/Streams/Conveyor.cs` (`IsStreaming` true, `Read(Stream)` and `Write(object, Stream)` are the only two members a streaming conveyor needs — see the remarks at the top of that file and `ScalarValue.cs:127`), and name it on `System.Error` in `src/engine/DAE/Schema/DataTypes.d4` in place of `System.BOPObjectConveyor`. Registration is automatic: `DAERegister.GetClasses()` (`src/engine/DAE/Register.cs`) registers every `Conveyor` subclass in the assembly as `System.<name>`, so the class name `System.ErrorConveyor` appears with no code change, and nothing else in the tree uses that name today. `System.BOPObjectConveyor` stays registered and keeps its meaning for its three remaining users.

The alternative — teaching `BOPObjectConveyor` to recognise an exception value and write a fault instead, with no D4 change — has exactly one advantage: it works on a catalog that was built before the change. It costs one class name that writes two formats and has to tell them apart on read. Take it only if the catalog rebuild below turns out to be unacceptable; otherwise the explicit class is the honest one.

## What changing the declaration costs, and what it does not

- **An existing instance's catalog keeps the old conveyor until it is rebuilt.** `DataTypes.d4` is run at catalog build time and the result is persisted, so the fix takes effect for a catalog built after it. That is already the settled direction (catalogs are rebuilt from scripts, not migrated), but it is what the migration note has to say.
- **The reference golden changes.** `tests/goldens/reference/system-library/types/System.Error.d4` names `System.BOPObjectConveyor` in its `create type` line; regenerate it with `DATAPHOR_UPDATE_REFERENCE_GOLDENS=1` and **read the diff** — that variable also rewrites `operator-inventory.txt` and every generated page under `docs/reference/system-library/tables/`, so only the one type golden should move. `ReferenceSignatureGoldenTest`'s difference table already carries `types/System.Error.md#Type Declaration` (the published 3.x page says `System.ObjectConveyor`, which the product has never matched), so that entry stands as it is; check whether the reviewer wants a second family recorded on it.
- **No compatibility surface is broken.** The D4-visible representation of `System.Error` (`Severity`, `Code`, `Message`, `InnerError`) is unchanged and, after the fix, is more completely preserved across the wire than it is today. No operator signature, assembly name, file format, error code, WCF contract or port changes. `DataphorFault` is a WCF contract shape and must be **used, not modified**.
- **Nothing new is disclosed to a client.** A wrapped host exception's fault carries `ServerContext`, which is the server-side stack trace — the same field the WCF fault path already sends to a client for a raised error. It does make an error value larger than the ~200 bytes BOP writes today; 946 bytes for the two-level case above.

## Two questions the fix ticket raised, both answered — do not re-chase

**"Is the empty table the right failure at all?"** It is not a silent empty answer: the error is reported beside the partial result, deliberately. `ScriptExecutionUtility.ResultsFromCursor` (`src/client/DAE.Client/ScriptExecutionUtility.cs`) builds the header and whatever rows it got in a `finally` — "Even if something fails (or aborts) build what we can" — while the exception still propagates to the caller's error list, which is what `D4Runner` prints after the result. Its `ReadRow` already renders a single unreadable *value* as `<error retrieving value: …>` rather than losing it. In the development environment the same failure reaches `Warnings.AppendError` through the catch in `DebugProcessesView.Debugger_PropertyChanged` and the one in `Debugger.DebuggerThread`. So there is no swallow site to fix and no second ticket here. (Read off the call sites, not driven through the user interface — if the hand pass after this fix shows an error that reaches nobody, that is a new finding, not this one.)

**"Is any other BOP-conveyed type affected?"** No. Outside `legacy/`, `class "System.BOPObjectConveyor"` appears on four D4 types; the other three convey `Schema.LibraryReference`, `Schema.FileReference` and `Schema.Library`, and all three round-trip cleanly with an empty `Deserializer.Errors` (measured on a representative value of each). Worth knowing while you are in the file, as a tripwire rather than work: `BOPObjectConveyor.Read` discards `Deserializer.Errors` entirely, so a BOP read that half-succeeded would come back as a value with missing members and no complaint. Dormant for all three types today.

## TODO

- Add `ErrorConveyor` to `src/engine/DAE/Streams/Conveyor.cs`: streaming, `Write` through `DataphorFaultUtility.ExceptionToFault` and `DataContractSerializer`, `Read` the inverse through `FaultToException`. Decide and comment what `Write` does with a value that is not an `Exception` (the type system should make it impossible; make the failure say so rather than throwing from inside the serializer).
- Name it on `System.Error` in `src/engine/DAE/Schema/DataTypes.d4`. Preserve that file's tabs, line endings and byte-order-mark state.
- Reproduction at the conveyor, the lowest layer: write and read back an exception and assert message, code, severity and the inner error's message survive; one case for an exception type that is not a `DataphorException`, which today round-trips with a fabricated message.
- Reproduction at the client stack: a fixture on `ClientStackTestFixture` asserting that the client and the engine agree on what an error value says. Use the two shapes measured above, and add the inner-error arm with the `1 div 0` script, whose inner exception is a real framework exception. Remember `tests/DAE.Server.Tests/DAE.Server.Tests.csproj` lists compiled files explicitly — a new file not added to it compiles into nothing and discovers no cases.
- Regenerate `tests/goldens/reference/system-library/types/System.Error.d4` and read the whole diff before committing it.
- Add the migration-notes entry under *D4, catalog and libraries*: what the physical representation of an error value is now, that a client can read one at last, and that a catalog built before the change keeps the old conveyor until it is rebuilt.
- Leave a `NOTE:` at `BOPObjectConveyor.Read` saying that it discards the deserializer's error list, that its three remaining types do not produce one today, and what to do if one ever does.
- Build first (`dotnet build Dataphor.slnx`), then run the targeted set: the two new fixtures by name, `ReferenceSignatureGoldenTest` (the regenerated golden), `ParserRoundTripCorpusTest` (that golden is one of its cases) and `RemoteValidateTest` (the other fixture on this client stack, so a change to the stack's setup shows up). No coverage script reaches a client, so none of them covers this diff. Name the filters used in the handoff.
