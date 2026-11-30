description: When the development environment stops a running program because it raised an error, the three windows that should show what stopped and where come up empty, with nothing said about why. Any program that reads an error value over a network connection to the server hits the same wall.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/DAE/Schema/DataTypes.d4, src/engine/Base/DataphorException.cs, src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/Serializer.cs, src/engine/DAE/Streams/Conveyor.cs, src/engine/DAE/Debug/Debugger.cs, src/engine/DAE/Debug/DebugNodes.cs, tests/DAE.Server.Tests/ClientStackTestFixture.cs
repro: verified
difficulty: medium
----
# An error value cannot be read back by a client

The D4 scalar type `System.Error` holds a .NET exception. Reading a table that has a column of that type works inside the server and **fails in any client program**, with the client reporting

```
Unable to construct for type (Alphora.Dataphor.DataphorException).
```

and the statement coming back as a table with the right columns and **no rows**. A reader who does not look at the error text sees an empty answer rather than a failure.

## How to see it

Against a started server, with the script runner out of the runtime layout's `bin` (`D4Runner.exe` is a client, so it goes through the same path a user's program does):

```
Debug.Start();
Debug.SetBreakOnException(true);
var LProcessID := StartProcess();
Debug.AttachProcess(LProcessID);
ExecuteAsync(LProcessID, 'begin var LA := 1; raise Error(''boom''); end;');
var LWaited := 0;
while (not exists (Debug.GetProcesses() where Process_ID = LProcessID and IsPaused)) and (LWaited < 5000) do
begin
	Sleep(50);
	LWaited := LWaited + 50;
end;
select Debug.GetProcesses();
```

The last statement fails with the text above. Two neighbouring statements show that the `Error` column is what fails and nothing else is wrong:

- `select Debug.GetProcesses() over { Process_ID, IsPaused, Locator, Line, LinePos, DidBreak };` returns the paused process correctly.
- `select Count(Debug.GetProcesses() where not(IsNil(Error)));` returns 1, so there is an error value to read.
- `select Debug.GetCallStack(LProcessID);`, whose row has no error column, returns both frames correctly.

Measured 2026-11-30 against a server started from a copy of the runtime layout.

## Where it comes from

`System.Error` is declared in [src/engine/DAE/Schema/DataTypes.d4](../../src/engine/DAE/Schema/DataTypes.d4) with `class "System.BOPObjectConveyor"`, so a value of it crosses the wire as BOP XML. `BOPObjectConveyor.Read` calls `Deserializer.Deserialize`, which constructs the object with `Activator.CreateInstance(type, new object[] { })` unless the type carries a `PublishDefaultConstructorAttribute` naming a signature. `Alphora.Dataphor.DataphorException` has neither a parameterless constructor nor that attribute — its constructors all take a message, a code or an inner exception — so the construction throws and the deserializer reports `UnableToConstruct`.

Nothing here was changed by the port: both the conveyor declaration and the exception's constructors are as they were at the 2008 open-source import. The likely reason it was never noticed is that the server's own tests run in process, where no value is conveyed.

## What it costs today

The development environment's **break on exception** is unusable. The stop itself works — the client is held in the raising statement and letting it go reports the error normally — but the environment reads a stopped program through `Debug.GetProcesses()`, so the Debug Processes, Call Stack and Stack windows are all empty while it is stopped, and no current-line arrow is drawn. The environment reports nothing: the empty answer is indistinguishable from "no process is stopped". A breakpoint inside an `except` block has the same problem, because the engine sets the error variable there too.

It is not only the debugger. `System.Reconcile()` returns `table { Sequence : Integer, Error : Error }`, so reconciling a device from any client program fails the same way; so would any application operator whose result carries an error.

## What a fix has to settle

Two shapes, and the choice is a judgement about the compatibility surface:

- **Make the exception constructible by BOP** — a parameterless constructor, or a `PublishDefaultConstructorAttribute` naming one of the existing signatures. Smallest change, and it keeps `System.Error`'s representation as it is. Check what the serializer actually writes first: a reader that cannot be given the message, the code and the severity is no better than one that throws.
- **Stop sending the exception object** and convey the error as the text and code the `Error` representation already publishes. A larger change, and it touches what a client sees of an error value.

Either way the fix owes a reproduction **at the client-stack layer, not over a socket**: `ClientStackTestFixture` in `tests/DAE.Server.Tests` already stands the shipped client stack up in the test process over the engine, which is the lowest layer where a value is conveyed at all.

## What else to check while you are in here

**`System.Error` is the only BOP-conveyed type with this problem; that question is answered.** Read on 2026-11-30 by the review of `ui-dataphoria-designers`: outside `legacy/`, `class "System.BOPObjectConveyor"` appears on exactly four D4 types - `System.Error` in `src/engine/DAE/Schema/DataTypes.d4`, and `LibraryReference`, `FileReference` and `LibraryDescriptor` in `src/engine/DAE/Schema/SystemCatalog.d4`. The other three convey `Alphora.Dataphor.DAE.Schema.LibraryReference`, `...Schema.FileReference` and `...Schema.Library` (which is what `SystemLibraryDescriptorNode` constructs), and all three have a parameterless constructor, so BOP can build them. So the fix is about one type and does not have to generalize - but a fix that makes BOP able to construct *any* exception, rather than `DataphorException` alone, is worth weighing, because a value of `System.Error` can hold an exception of any type the engine wrapped.

Also worth a moment: whether the empty table is the right failure at all. The read throws inside the conveyor and the client ends up with the right columns and no rows, so a caller that does not look at an error text cannot tell this from "nothing matched". Whatever the conveyance fix turns out to be, a reader that cannot decode a value should surface a failure rather than an empty answer, and if that is a separate change it should be said so here rather than lost.
