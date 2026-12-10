description: In the visual form designer, copying an element by dragging it onto another one used to fail outright; it now works, but the copy silently loses the settings that point at elements outside it, so a copied grid comes out with no data behind it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs
difficulty: easy
repro: verified
----
# Copying an element in the form designer: the crash is fixed, the lost references are not

The fix stage reproduced the defect, fixed it, and left one arm of the same site for this stage. Both arms are one line in `DesignerNode.CopyFromNode` (`src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs:207`), which copies a form element by serializing it and reading it straight back.

## What already landed in the fix stage

**The crash.** `CopyFromNode` serialized `source` — the row in the designer's tree view, a Windows Forms `TreeNode` — instead of `source.Node`, the form element that row stands for. Reproduced in `tests/UI.Tests/FormDesignerCopyNodeTest.cs`: before the change the gesture ended in `Alphora.Dataphor.BaseException: Class (designernode) not found.`, thrown out of the deserializer on the document's root element, so the copy was never made. The one-word change to `source.Node` is in the tree and that fixture passes.

The fixture is the first in the suite that drives a form designer gesture: it starts a hosted server with the `Frontend` library registered, opens a Windows frontend session over it, hands a stand-in `IDataphoria` to the real `FormDesigner` constructor, builds a `DesignerTree` over a small form document and calls `CopyFromNode` directly — the method both gestures reach, so no drag and no window are needed. The second arm's case belongs in the same fixture.

## The arm this ticket owes: a copy loses what it points at

`CopyToClipboard` (line 127) sets `serializer.RemoveReferencesToObjectsNotSerialized = false` before it serializes; `CopyFromNode` does not, and the serializer's default is `true`. That flag, in `BOP.Serializer.EndFixups` (`src/engine/Base/BOP/Serializer.cs:107`), deletes every attribute that names an instance the serialization did not itself write — which for a copy of one element is every attribute pointing at anything outside it.

Measured 2026-12-09 in the new fixture, with a form document holding a source named `Source1` and a grid carrying `source="Source1"`, copying the grid onto a sibling container:

| serializer | the copy's `Source` | reported to the errors pane |
| --- | --- | --- |
| as it is now (flag left at `true`) | `<null>` | nothing |
| with `RemoveReferencesToObjectsNotSerialized = false` | `Source1` | nothing |

So a dragged copy of a grid, a list, a text box — anything bound to a source — arrives unbound and silent, and the same gesture through *Copy* and *Paste* on the clipboard arrives bound, because that path sets the flag. The deserializer in `CopyFromNode` already resolves such names against the live tree (`DeserializeFindReference` → `Node.HostNode.FindNode`), so nothing else has to change for the attribute to be honoured once it survives the write.

**The recommendation is to set the flag, matching the clipboard path.** Two gestures that a user reads as the same gesture should produce the same copy, and the attribute the flag keeps is a name the deserializer can resolve. The argument against: a copy whose reference points outside itself is a copy that is not self-contained, so a user who then moves the copy to another form gets a name that resolves to nothing there — but that is already true of every clipboard copy, and the alternative silently discards a setting the author wrote.

## What is *not* in this ticket

`CopyFromNode` also loses the attributes and child elements that *this* session's load could not read, because the serializer is never handed the designer's unread-content store. That arm is owned by `bug-live-form-designer-save-drops-what-it-could-not-load` in `backlog/`, which names this method and needs `BOP.UnreadContent` to grow a merge. Do not take it on here.

No migration-notes entry is proposed. The wrong argument has been in this method since 2008 (`git log -S` lands on the pre-modernization "New coding conventions" commit), so the gesture failed the same way on .NET Framework; nothing an application contains changes, and no public type or member moves. If the reference arm is judged to be a change an author would need telling about, the page for it is `docs/migration-notes/forms-and-the-windows-client.md`.

## TODO

- Set `serializer.RemoveReferencesToObjectsNotSerialized = false` in `CopyFromNode`, beside the `CreateSerializer()` call, with a one-line comment saying why — that a copied element keeps the settings naming elements outside the copy, as the clipboard copy does.
- Add a second case to `tests/UI.Tests/FormDesignerCopyNodeTest.cs` over the measured document above: a source, a grid carrying `source=`, and a sibling container the grid is copied onto; assert the copy's `Source` is the original source and that nothing was reported to the errors pane. The fixture's `StandInDataphoria.ReportedWarnings()` is the counter.
- Build (`dotnet build Dataphor.slnx`) and run the targeted set: `dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~DataphoriaFormConstructionTest"` — 10 cases, 13 seconds, all passing as of the fix stage.
