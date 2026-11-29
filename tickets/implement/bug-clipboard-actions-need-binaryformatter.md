description: A form's copy and paste buttons cannot move a row through the clipboard: the packing the copy used is a feature the current .NET runtime switched off, so the paste fails. Pack the row in a plain block of bytes instead.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/ClipboardAction.cs, src/client/Frontend.Client/ClientException.cs, src/client/Frontend.Client/ClientException.resx, tests/UI.Tests/ClipboardActionTest.cs, tests/UI.Tests/UI.Tests.csproj, docs/contributing/node-type-checklist.md, docs/migration-notes.md
repro: verified
difficulty: medium
----
# Carry a form's clipboard row as bytes instead of a serialized object

A form document can carry a `copyaction` and a `pasteaction`, each with `dataargument` children naming the columns to move. `CopyAction.InternalExecute` reduces those columns to a `SerializableParamData` - names, type names, modifiers and the row's physical bytes - and puts that object on the clipboard under a private format name, `DataphorData` by default. `PasteAction.InternalExecute` casts whatever is under that name back to `SerializableParamData`.

Putting a .NET object under a private clipboard format means BinaryFormatter, and .NET 9 and later refuse it. The refusal is not an exception the caller sees: `Clipboard.SetData` succeeds, the clipboard afterwards really does report the format, and `Clipboard.GetData` hands back a `NotSupportedException` **object** - so the copy looks as if it worked and the paste fails with `InvalidCastException: Unable to cast object of type 'System.NotSupportedException' to type '...SerializableParamData'`.

## What was measured, 2026-11-29

The fix stage wrote the automated reproduction the gardener asked for and ran it before touching any product code: an `[Apartment(ApartmentState.STA)]` case in `tests/UI.Tests` that puts a `SerializableParamData` on the clipboard under a test format name and reads it back, with no window, no form and no desktop interaction. It failed exactly as the probe form did:

```
what came back off the clipboard: System.NotSupportedException - System.NotSupportedException: BinaryFormatter
serialization and deserialization are disabled within this application. See https://aka.ms/binaryformatter
  Expected: instance of <Alphora.Dataphor.Frontend.Client.Windows.SerializableParamData>
  But was:  <System.NotSupportedException: BinaryFormatter serialization and deserialization are disabled ...>
```

So the gardener's doubt is answered: the defect is real and is not an artifact of someone using the desktop while the client ran. `Clipboard.SetData` did not throw and `Clipboard.ContainsData` returned true, which is why nothing reported a problem until a form actually pasted.

Four further facts were measured the same way, and they are what decides the representation below. The clipboard class in play is `System.Windows.Clipboard` from `PresentationCore` - the WPF one, not the Windows Forms one - because `ClipboardAction.cs` imports `System.Windows` and the assembly is built with both toolkits.

- A `string` under a private format round-trips intact, non-ASCII included.
- A `byte[]` under a private format round-trips intact, **and still does after `Clipboard.Flush()`**, which renders the data into the native clipboard and releases the managed object. That is the evidence that a byte array is carried at the format level rather than held as a managed reference, so it will survive the journey to another process the way a real copy and paste does.
- A `MemoryStream` round-trips too, and comes back as a `MemoryStream`.
- A payload of a different type under our own format name comes back as its own type (a `string` read where a `SerializableParamData` was expected is simply a `string`), so a type check on paste is enough to recognize something that is not ours.

The probe fixtures were measurement scaffolding and are not in the tree; the reproduction case is in this ticket, below, to be landed with the fix. It is not in the tree either, because it fails today and a red test on the branch would stop continuous integration for every other ticket.

## The payload to write

One self-describing block of bytes, placed under the same format name with `Clipboard.SetData`, read back with `Clipboard.GetData` and type-checked:

```
"DPH4"              4 bytes, ASCII, written raw with no length prefix
int32   version     1
int32   count       number of parameters, always at least one
  repeated count times:
    string  name      length-prefixed UTF-8, as BinaryWriter writes a string
    string  typeName  the same
    byte    modifier  a SerializableParamModifier value
int32   dataLength  length of the row's physical bytes, or -1 when there are none
byte[]  data        the row's physical bytes
```

`BinaryWriter` and `BinaryReader` over a `MemoryStream` write and read all of this as it stands: `Write(string)` is already a length-prefixed UTF-8 string, and the fixed little-endian byte order is a detail two copies of the same client never disagree about. The magic goes in so that a block of bytes left under the same format name by something else is rejected rather than misread, and the version so that a later change to the layout can say so rather than crash.

This is the smallest representation that satisfies the three requirements the fix ticket set out. It carries values whose native form is a byte array, because the row's physical bytes are already a byte array and nothing re-encodes them. It costs no size: a string payload would have meant Base64 and a third more bytes for no gain. And a `MemoryStream` would work equally well but buys nothing a byte array does not.

The two existing `DataParamSerializer` methods - the `DataParams` to `SerializableParamData` reduction and its inverse - stay exactly as they are; they are the useful half and are not what broke. The encode and decode pair goes beside them on the same class.

## Two decisions this records, with their tradeoffs

**The default format name stays `DataphorData`.** Changing it, so that a payload written by a 3.1 client could never be mistaken for a 4.0 one, was considered and rejected. `ClipboardFormatName` is a published property of both nodes with `DefaultValue("DataphorData")`, and a form document that omits the attribute means `DataphorData` today; changing the default would change what every such existing document means, which is a compatibility surface spent on a case the type check already handles. The cost of keeping it: a 4.0 client asked to paste a payload a 3.1 client left on the clipboard shows a clear error rather than leaving the trigger disabled. That is the better of the two anyway - silence is what made this defect hard to find in the first place.

**Copy and paste no longer interoperate between a 3.1 client and a 4.0 one.** Unavoidable: the old payload cannot be read on .NET 10 at all, whatever it is named. The plan already says a 3.1 client is not expected to talk to a 4.0 server, so this sits inside an existing boundary rather than drawing a new one - but it is a decision rather than an accident and it belongs in the migration notes.

## The second arm: pasting a parameterless payload

At the same site, `PasteAction.InternalExecute` iterates the decoded parameters with no null check, and `DataParamSerializer.SerializableParamDataToDataParams` returns null when the payload carries no parameters - so that path is a `NullReferenceException` waiting to happen. It is dormant today rather than reachable: `BaseArgument.CollectArguments` creates its collection only when it has a first item to put in it (`src/client/Frontend.Client/DataAction.cs`, `DataArgument.CollectArguments`), so a copy action either puts nothing on the clipboard or puts at least one parameter there. Fix it in this ticket with the guard it wants - a paste with nothing to apply does nothing - rather than leaving it for whoever first writes a payload by hand.

## Tests to land

Both cases go in a new `tests/UI.Tests/ClipboardActionTest.cs`, `[TestFixture]` and `[Apartment(ApartmentState.STA)]`, added to the `Compile` list in `tests/UI.Tests/UI.Tests.csproj` in alphabetical order (the project lists its files explicitly; default items are off). No change to the project's properties is needed - `System.Windows.Clipboard` already resolves there through the project reference to `Frontend.Client.Windows`, which was verified by compiling the reproduction.

**The reproduction**, which fails today and must pass after the fix. This is the case that was written and run, with the clipboard call replaced by the new encode and decode pair:

```csharp
[Test]
public void ParamDataSurvivesTheClipboard()
{
    SerializableParamData data = new SerializableParamData();
    data.Params = new SerializableParam[1];
    data.Params[0].Name = "AValue";
    data.Params[0].TypeName = "System.String";
    data.Params[0].Modifier = SerializableParamModifier.In;
    data.Data.Data = new byte[] { 1, 2, 3, 4 };

    Clipboard.SetData(TestClipboardFormatName, DataParamSerializer.<encode>(data));

    Assert.That(Clipboard.ContainsData(TestClipboardFormatName), Is.True);

    object back = Clipboard.GetData(TestClipboardFormatName);
    Assert.That(back, Is.InstanceOf<byte[]>(), "what came back off the clipboard: " + ...);

    SerializableParamData result = DataParamSerializer.<decode>((byte[])back);
    // name, type name, modifier and Data.Data all back as they went in
}
```

Use a test format name of this fixture's own, not `DataphorData`: the case writes to the machine's real clipboard, and it should not disturb what a person had on it under the name a running client uses.

**A row with a binary value, end to end.** The one thing the case above never exercises is `Data.Row.AsPhysical` - the step that turns real column values into the bytes the payload carries - so one case should go through it: host a server with `HostedServerInstance` (as `AttachedDataViewTest` does), take `DataSession.UtilityProcess`, build a `DataParams` with a `String` value and a small `Binary` one, and run it through the whole path the actions use: `DataParamsToSerializableParamData`, encode, clipboard, decode, `SerializableParamDataToDataParams`. Compare the values that come back. Keep the binary value small - a few bytes - for the reason in the next paragraph.

A tripwire to record at the site while you are there, not to act on: `DataParamsToSerializableParamData` already carries a comment that it cannot release overflow streams the way the server's copy of this logic does ("Not able to adapt this without adding a common StreamManager public property"). A value large enough to live in an overflow stream may therefore not be inside the physical bytes at all - which would have been true of 3.1 as well, so it is not this ticket's defect and is not measured here. Add a `NOTE:` saying so, so that the next person who meets a multi-megabyte value through a `copyaction` knows where to look.

## Documentation to update in the same commit

- `docs/migration-notes.md`: the existing `pasteaction` row says the payload change is tracked separately and not fixed - update it, and say plainly that a 3.1 client and a 4.0 client cannot copy and paste to each other.
- `docs/contributing/node-type-checklist.md`: the `copyaction` and `pasteaction` rows (lines 120 and 121) and the "Behaviour that is not a node type" row at line 175 all name this ticket as owning the defect. Turn them into what was fixed and how it was verified.

## Not in scope

The `image` element's own copy and paste (`ImageAspect.WMCopy` and `WMPaste` in `src/windows/DAE.Client.Controls/ImageAspect.cs`) is a different path with a different fault, and `35.2`'s notes on it were taken while a person was using the desktop, so they are unreliable. Do not fold it in.

## TODO

- Add the encode and decode pair to `DataParamSerializer` in `src/windows/Frontend.Client.Windows/ClipboardAction.cs`, in the layout above, with a `BinaryWriter`/`BinaryReader` over a `MemoryStream`. Leave the two existing conversion methods alone.
- Keep `SerializableParamData`, `SerializableParam` and `SerializableRowBody` public and `[Serializable]` as they are - extensions may name them, and removing the attribute buys nothing - and add a `NOTE:` on `SerializableParamData` saying the attribute is no longer how the payload crosses the clipboard, so that nobody puts the object back on it.
- Change `CopyAction.InternalExecute` to put the encoded bytes on the clipboard.
- Change `PasteAction.InternalExecute` to read the bytes, check the type, the magic and the version, and decode; and to do nothing when the decoded parameters are null.
- Add one `ClientException.Codes` value for a clipboard payload that is not ours or is of a version this client does not know - `201150` is the next free code - with its message in `src/client/Frontend.Client/ClientException.resx`. Say in the message that the clipboard does not hold Dataphor data from this version of the client. `docs/reference/error-codes.md` lists prefixes rather than individual codes, so it needs no change; check that before relying on it.
- Add `tests/UI.Tests/ClipboardActionTest.cs` with the two cases above, and its `Compile` item in `tests/UI.Tests/UI.Tests.csproj`.
- Record the overflow-stream tripwire as a `NOTE:` at `DataParamsToSerializableParamData`.
- Update `docs/migration-notes.md` and `docs/contributing/node-type-checklist.md` as above.
- Build `Dataphor.slnx`, then run the targeted tests: `dotnet test tests/UI.Tests --filter "FullyQualifiedName~ClipboardActionTest"` for the new cases, and `--filter "FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~NodeTypeRegistrationTest"` because the checklist document and the node-type table are both read back by tests. Name the filters in the handoff.
- Preserve each file's tabs, CRLF line endings and byte-order-mark state. `ClipboardAction.cs`, `UI.Tests.csproj` and the test files in that folder all have a UTF-8 byte-order mark.
