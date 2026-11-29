description: A form's copy and paste buttons can move a row through the clipboard again. The row used to be packed in a way the current .NET runtime switched off, so the paste always failed; it now travels as a plain block of bytes.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/ClipboardAction.cs, src/client/Frontend.Client/ClientException.cs, src/client/Frontend.Client/ClientException.resx, tests/UI.Tests/ClipboardActionTest.cs, tests/UI.Tests/UI.Tests.csproj, docs/migration-notes.md, docs/contributing/node-type-checklist.md, docs/modernization-plan.md
----
# Complete: a form's clipboard row crosses as bytes, not as a serialized object

## What the defect was

A form document can carry a `copyaction` and a `pasteaction`, each with `dataargument` children naming the columns to move. The copy reduced those columns to a `SerializableParamData` - names, type names, modifiers and the row's physical bytes - and put **that object** on the clipboard under a private format name, `DataphorData` by default. An object under a private clipboard format is carried by BinaryFormatter, which .NET 9 and later refuse, and the refusal is silent in the worst way: `Clipboard.SetData` succeeds, the clipboard afterwards really does report the format, and `Clipboard.GetData` hands back a `NotSupportedException` **object** - so the copy looked as if it had worked and the paste failed with `InvalidCastException: Unable to cast object of type 'System.NotSupportedException' to type '...SerializableParamData'`.

## What shipped

`ticket(implement): bug-clipboard-actions-need-binaryformatter` added an encode and decode pair to `DataParamSerializer` in `src/windows/Frontend.Client.Windows/ClipboardAction.cs` and changed both actions to use it. The payload is a self-describing block of bytes written with a `BinaryWriter` over a `MemoryStream`:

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

`CopyAction.InternalExecute` puts the encoded bytes on the clipboard; `PasteAction.InternalExecute` rejects anything that is not a `byte[]`, decodes, and does nothing when the decoded parameters are null. The two existing `DataParams` reduction methods are untouched. A payload that is not this client's is reported as `ClientException.Codes.InvalidClipboardPayload` (201150), new in `src/client/Frontend.Client/ClientException.cs` and its `.resx`.

Two decisions it records, both made at the fix stage and both unchanged: the default clipboard format name stays `DataphorData`, because it is a published property default that every form document omitting the attribute means; and a 3.1 client and a 4.0 client can no longer copy and paste to each other, because the old payload cannot be read on .NET 10 at all whatever it is named. Both are in `docs/migration-notes.md`.

## Review findings

### What was checked, and how

The implement diff was read first, on its own, before the handoff summary. Then: the decode read against every block shape it can be handed (foreign bytes, truncated, wrong version, malformed length prefix, bad modifier byte, inconsistent lengths, and a payload with no params at all); the encode read for what it can be handed from the shipped path; both read against the inverse conversion that consumes the result, which is where a half-decoded payload would land; resource cleanup on all four streams and readers and on the two `Data.Row` uses; the compatibility surfaces the project rules list (no D4 semantics, no registered class names, no assembly or namespace names, no file formats, no WCF contract shapes, no ports, and the clipboard format name unchanged); the error-code allocation (201150 is the next free code, and `docs/reference/error-codes.md` lists prefixes rather than individual codes, so it needed no change - confirmed); and every document the change touched, plus the three others that mention the clipboard actions.

Commands, all from the repository root:

- `dotnet build Dataphor.slnx` - 0 errors, 187 warnings, every one of them pre-existing and named in the plan. The handoff's "0 errors, 0 warnings" was the touched projects, not the solution; the solution figure is the one to compare against next time.
- `dotnet test tests/UI.Tests --filter "FullyQualifiedName~ClipboardActionTest"` - 3 of 3, 4 s.
- `dotnet test tests/UI.Tests` - 91 of 91, 9 s. This is the ring wider the project rules ask for: every other Frontend fixture a change to either client assembly could show up in, `FrontendClientResourceTest` for the changed `.resx`, and the two fixtures that read the node-type checklist document back. `tests/Frontend.Client.WPF.Tests` is not a test project - no test SDK, four XAML files and a `Window1` - so the ring stops at `tests/UI.Tests`.
- `python tools/docs-size-check/check_size.py` - 13 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs` - 510 files, 3798 links, 0 errors.

Continuous integration had **not** covered this change when the review ran: the run for the implement commit (`46298964140`) was still queued behind the previous ticket's, which the workflow's concurrency group allows deliberately. See the clipboard tripwire below.

### Found and fixed in this pass

**The decode accepted a payload the inverse conversion cannot consume.** A block claiming one or more params with `dataLength` of -1 passed every guard, and `SerializableParamDataToDataParams` then sets `Row.AsPhysical` from those absent bytes - a `NullReferenceException` inside the engine instead of the one clear error the decode's own remarks promise. Verified by removing the new guard and re-running the case: the decode returned normally where it should have thrown. The encode cannot produce that combination (`Row.AsPhysical` never answers null), so the fix is to reject it: a `dataLength` below zero is now only accepted with a param count of zero, which is the one payload that legitimately carries no row bytes.

**Two of the reader's own exceptions escaped as themselves.** The decode caught `EndOfStreamException` only. `BinaryReader.ReadString` also raises `FormatException` for a malformed string length prefix and `IOException` for a negative one, and both say exactly the same thing about the bytes in hand - they are not a payload this client wrote. Verified: a block of five `0xFF` bytes where a param name belongs surfaced as `FormatException: Too many bytes in what should have been a 7-bit encoded integer`. The catch is now `IOException` (which `EndOfStreamException` is) or `FormatException`, and it carries the reader's exception as the inner one so the diagnosis is not lost. `ClientException` derives from `System.Exception` and from neither of those, so the guards that throw inside the `try` still pass through untouched.

**A stale status claim in the plan.** `docs/modernization-plan.md`'s "Where gate G3's first half stands" paragraph still said "the clipboard actions are broken on .NET 10 for a reason the pass found and filed". That sentence is the gate's current-status assessment rather than a record of what a past pass did, so it now says the fix has landed, names its reproduction, and keeps the one part of it that is still true - that nobody has driven the probe form again.

### Tripwires recorded, not acted on

- **`NOTE:` in the remarks of `tests/UI.Tests/ClipboardActionTest.cs`**: these are the first cases in the repository to use the clipboard, and two of them need a window station that can open it. That holds on a desktop and is expected to hold on the continuous-integration runner, which already creates and shows real windows in this assembly - but it was not measured there, because the run was queued. The note says what the failure would look like (`CLIPBRD_E_CANT_OPEN`, or an `ExternalException` out of `SetData`) and what to do if it ever happens: report those two cases Inconclusive there and keep the third, which touches no clipboard.
- Two tripwires the implement stage recorded are unchanged and were re-read rather than re-litigated: the overflow-stream `NOTE:` at `DataParamsToSerializableParamData` (a value large enough to live in an overflow stream may not be inside the physical bytes; true of 3.1 as well, not measured), and the `[Serializable]`-is-no-longer-the-mechanism `NOTE:` on `SerializableParamData`.

### Tickets filed: none, and why

- **The probe form has still not been driven since the fix.** Not filed, and not a defect: the record already carries it in three places - both node-type checklist rows say `fixed, not re-observed`, and the plan's gate paragraph now says so too - and a ticket whose whole content is "press two buttons and look" would restate what the checklist exists to hold. This review could not close it either: the path needs a desktop, a hosted server and synthetic input into a Windows Forms trigger.
- **No general guard that every error code resolves to a resource string.** The new 201150 entry is read back by a test, but nothing checks the set. Climbing to that rung found the guard already exists and is already tracked as disabled: `TestExceptionsNode` in `tests/libraries/TestFramework.Coverage.Base/Source/TestNodes.cs` is the pass, it is commented out, and `tests/DAE.Server.Tests/coverage-manifest.json` carries the `Exceptions` script with exactly that reason recorded against it. Nothing to add.
- **Cross-process copy and paste is still not measured with two client processes.** The evidence remains the fix stage's measurement that a `byte[]` under a private format survives `Clipboard.Flush()`, which is what rules out its being held as a managed reference rather than carried at the format level. That measurement is recorded in the encode's own remarks, which is where someone doubting it would look; a second note would be noise and a ticket would be a request to re-measure something already measured a sound way.
- **The three guards the implementer flagged as beyond the ticket** - a param count bounded by the block's remaining length, a data length bounded the same way, and a modifier byte range check - were the reviewer's to agree with or cut. Kept, and completed with the two arms above. A bogus modifier stays on the one clear error rather than reaching `ArgumentOutOfRangeException`, and appending a value to `SerializableParamModifier` later would make the range check reject it rather than misread it, which is the safe direction.

### Tests: what changed, and what was left alone

All three cases are in `tests/UI.Tests/ClipboardActionTest.cs`. None was cut: none restates the implementation, none verifies a mock, and the project's own rule asks a re-hosted subsystem for a characterization test.

- `ParamDataSurvivesTheClipboard` - the reproduction, unchanged.
- `ARowWithAStringAndABinaryValueSurvivesTheWholePath` - the characterization of the whole path, unchanged. It is the only case that reaches `Row.AsPhysical`, the step that turns real column values into the payload's bytes.
- `ABlockThatIsNotOursIsRejected` - **extended**, from the one foreign-bytes arm to the five ways a block can fail to be one of ours, which is the contract the decode's remarks claim and only one arm of which was pinned. Two of those arms are the reproductions of the two defects above. It is still one test for one behaviour: the arms share a helper that asserts the one error code and the message read back out of `ClientException.resx`, and the four marker bytes are spelled out in the test rather than read from the product, so a change to the layout has to be made in two places to go unnoticed.

No new test was added for `PasteAction.InternalExecute` itself. Its type check and its null-params guard both need an activated node tree inside a running form, which is the same reason the trigger fix in `35.2-ui-windows-client-runs` landed without one; what is covered is the decode those two feed.

### Things read and deliberately left alone

- **No new migration note for this pass.** The existing entry already says a payload that is not this client's is reported with error 201150; making that true of two more malformed shapes does not change what an application or an extension sees.
- **No architecture page.** The payload is private to two nodes in one assembly rather than a contract between components, so it belongs where it is - in the code's own remarks and in the migration notes, where an extension author looking for it will be.
- **`Row.AsPhysical` is exact-sized here.** Its getter has a second branch that returns `MemoryStream.GetBuffer()`, which would pad the payload out to the stream's capacity; nothing in the tree overrides `IsPhysicalStreaming`, so that branch is unreachable and the payload carries no padding. Checked because it would otherwise have been a silent size cost on every copy.
- **A `copyaction` that collects no params leaves whatever was on the clipboard there**, so a paste straight afterwards applies the older row. Unchanged from 3.1, outside this diff, and the guard the implementer added means the empty payload itself is handled.
- **`PasteAction.Deactivate` dereferences `_notifier` without a null check.** It arrived with the trigger fix in `35.2-ui-windows-client-runs` rather than with this change, and it is only reachable if the notifier's constructor threw. Noted here rather than widened into this ticket.
- **The `image` element's own copy and paste** (`ImageAspect.WMCopy` and `WMPaste` in `src/windows/DAE.Client.Controls/ImageAspect.cs`) was out of scope at the fix stage and stays out: a different path with a different fault, and its checklist row is unchanged.
