description: A form's copy and paste buttons can move a row through the clipboard again. The row used to be packed in a way the current .NET runtime switched off, so the paste always failed; it now travels as a plain block of bytes.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/ClipboardAction.cs, src/client/Frontend.Client/ClientException.cs, src/client/Frontend.Client/ClientException.resx, tests/UI.Tests/ClipboardActionTest.cs, tests/UI.Tests/UI.Tests.csproj, docs/migration-notes.md, docs/contributing/node-type-checklist.md
difficulty: medium
----
# Review: a form's clipboard row crosses as bytes, not as a serialized object

## What the defect was

A form document can carry a `copyaction` and a `pasteaction`, each with `dataargument` children naming the columns to move. The copy reduced those columns to a `SerializableParamData` - names, type names, modifiers and the row's physical bytes - and put **that object** on the clipboard under a private format name, `DataphorData` by default. Putting a .NET object under a private clipboard format means BinaryFormatter, and .NET 9 and later refuse it. The refusal is silent in the worst way: `Clipboard.SetData` succeeds, the clipboard afterwards really does report the format, and `Clipboard.GetData` hands back a `NotSupportedException` **object** - so the copy looked as if it had worked and the paste failed with `InvalidCastException: Unable to cast object of type 'System.NotSupportedException' to type '...SerializableParamData'`.

## What changed

**One new payload, in `DataParamSerializer`** (`src/windows/Frontend.Client.Windows/ClipboardAction.cs`). A self-describing block of bytes written with a `BinaryWriter` over a `MemoryStream` and read back with a `BinaryReader`:

```
"DPH4"              4 bytes, ASCII, raw, no length prefix
int32   version     1
int32   count       number of parameters
  repeated count times:
    string  name      length-prefixed UTF-8, as BinaryWriter writes a string
    string  typeName  the same
    byte    modifier  a SerializableParamModifier value
int32   dataLength  length of the row's physical bytes, or -1 when there are none
byte[]  data        the row's physical bytes
```

The pair is `DataParamSerializer.SerializableParamDataToBytes` and `DataParamSerializer.BytesToSerializableParamData`, both public, both sitting beside the two existing conversion methods - which are untouched, because the `DataParams` to `SerializableParamData` reduction is the useful half and is not what broke.

**`CopyAction.InternalExecute`** puts the encoded bytes on the clipboard instead of the object. **`PasteAction.InternalExecute`** reads the clipboard, rejects anything that is not a `byte[]`, decodes, and returns without doing anything when the decoded parameters are null - the second arm the ticket asked for, a dormant `NullReferenceException` where `SerializableParamDataToDataParams` answers null for a payload with no parameters.

**One new error code**, `ClientException.Codes.InvalidClipboardPayload` = 201150, with its message in `ClientException.resx`: "The clipboard does not hold Dataphor data from this version of the client." Raised for a payload that is not a byte array, whose magic does not match, whose version is not 1, or that ends part way through. `docs/reference/error-codes.md` lists prefixes rather than individual codes, so it needed no change - checked.

**Two decisions this records**, both from the fix stage and both unchanged by the implementation: the default format name stays `DataphorData`, because it is a published property default and every form document that omits the attribute means it; and a 3.1 client and a 4.0 client can no longer copy and paste to each other, because the old payload cannot be read on .NET 10 at all whatever it is named. Both are in `docs/migration-notes.md` now.

## How to validate it

**Build and the targeted tests** (what was run, verbatim):

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~ClipboardActionTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~FrontendClientResourceTest"
```

Build: 0 errors, 0 warnings. Tests: 8 of 8 passed, about 6 seconds. The last two filters are there because the checklist document and the shipped node-type table are read back by tests, and because `ClientException.resx` changed.

**A ring wider, for this stage:** the rest of `tests/UI.Tests` - `dotnet test tests/UI.Tests --no-build` - which adds the other Frontend fixtures (`FrontendClientSerializationTest`, `WindowsFormConstructionTest`, `FormDocumentNodeTreeTest`, `ControlConstructionTest`, `AttachedDataViewTest`) that a change to either Frontend assembly could show up in. That project hosts a server in two of its fixtures, so expect a couple of minutes rather than seconds.

**By hand, if a desktop is available** - this is the gap below: open the `ProbeControls` probe form in the Windows client, press the `copyaction` trigger on a row, then the `pasteaction` trigger, and check the columns arrive. That is the one path nothing automated covers end to end.

## Tests added, and what each one verifies

All three are in the new `tests/UI.Tests/ClipboardActionTest.cs`, `[TestFixture]` and `[Apartment(ApartmentState.STA)]` because the clipboard in play is `System.Windows.Clipboard`, the WPF one. They write to this machine's real clipboard - there is nothing to stand in for it and the fault was about the real one - under a format name of the fixture's own, never `DataphorData`.

- `ParamDataSurvivesTheClipboard` - param data goes through encode, the real clipboard and decode and comes back with its name, type name, modifier and row bytes intact. This is the fix stage's reproduction with the clipboard call swapped for the new pair; it is what proves the new payload crosses where the object did not.
- `ARowWithAStringAndABinaryValueSurvivesTheWholePath` - the whole path a `copyaction` and `pasteaction` take, with a server hosted in this process: `DataParams` to `SerializableParamData`, encode, clipboard, decode, back to `DataParams`. The only case that reaches `Row.AsPhysical`, the step that turns real column values into the payload's bytes. The binary value is three bytes deliberately; see the tripwire below.
- `ABlockThatIsNotOursIsRejected` - a foreign block of bytes raises the new error, with the message read back out of `ClientException.resx`. **Beyond the two cases the ticket listed**, and added deliberately: it is the path a 4.0 client takes when asked to paste what a 3.1 client left behind, which is the cost of keeping the format name, and it is the only thing that proves the new resource entry resolves rather than falling back.

The fixture starts its server lazily rather than in a `[OneTimeSetUp]`, so that a server that failed to start could not fail the two cases that are the reproduction of a clipboard defect.

## Known gaps - read these before signing off

- **Nothing was re-observed on screen.** The fix is verified by the three automated cases only; the `ProbeControls` probe form has not been driven again since. Both checklist rows say so: their status is `fixed, not re-observed` rather than `works`. If this stage can run the client, that is the strongest remaining check.
- **`PasteAction.InternalExecute` itself has no test.** Its type check and its null-parameters guard both need an activated node tree inside a running form, which is the same reason the trigger fix in `35.2-ui-windows-client-runs` landed without an automated reproduction. What *is* covered is the decode those two feed, and `BaseArgument.ApplyArguments` and the `Modifier.Out` rewrite are untouched by this change.
- **Cross-process copy and paste was not measured here.** The evidence that it works is the fix stage's measurement that a `byte[]` under a private format still reads back after `Clipboard.Flush()` - which renders the data natively and releases the managed object - not a second client process. Two 4.0 clients on one desktop would settle it.
- **Three guards go beyond what the ticket specified**, and are the reviewer's to agree with or cut: a parameter count bounded by what the block's remaining length could describe, a data length bounded the same way, and a modifier byte range check. The first two keep a corrupt or forged block from asking for a huge allocation (`BinaryReader.ReadBytes` allocates up front); the third keeps a bogus modifier on the one clear error rather than on `ArgumentOutOfRangeException` from the existing conversion method.
- **A null parameter name or type name would throw `ArgumentNullException` from `BinaryWriter.Write(string)`.** Left alone: both come from a `DataParam`'s own name and its data type's name, neither of which is ever null on the shipped path, and a defensive `?? String.Empty` would silently write a nameless parameter rather than fail.
- **The magic is `DPH4` and the version is the mechanism for change.** A future client reading this payload matches on the magic and the version, not on a product version; a layout change bumps the version and the old client reports the clear error. Nothing here depends on the "4" beyond its being four fixed bytes.
- **Not in scope, and still unfixed:** the `image` element's own copy and paste (`ImageAspect.WMCopy` and `WMPaste` in `src/windows/DAE.Client.Controls/ImageAspect.cs`) is a different path with a different fault, and the checklist row for it is unchanged.

## Tripwires recorded, not acted on

- `NOTE:` at `DataParamSerializer.DataParamsToSerializableParamData`, beside the pre-existing `TODO` about `EnsureOverflowReleased`: because that call could not be adapted, a value large enough for the row to hold it as an overflow stream rather than inline may not be inside the physical bytes the payload carries - so a `copyaction` on a multi-megabyte value is the first place to look if one ever comes back empty. True of 3.1 as well, so not something the port changed, and not measured.
- `NOTE:` on the `SerializableParamData` struct: `[Serializable]` is no longer how it crosses the clipboard. The attribute stays - removing it from a public type buys nothing and an extension may serialize one itself - but nobody should put the object back on the clipboard.

## One unrelated thing fixed in passing

`docs/migration-notes.md` had two table rows joined onto one line by a `||`, a line-wrap accident that made both render as one broken row. Split back apart in the same commit; no wording changed.
