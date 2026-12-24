description: Designing a screen that is already running, and copying or cutting and pasting a piece of a screen, now keep the parts this installation could not read, as an ordinary save in the visual designer already did. Check that work.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Interfaces.cs, src/client/Frontend.Client/Host.cs, src/engine/Base/BOP/UnreadContent.cs, src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerTree.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md
difficulty: medium
repro: verified
severity: corruption
likelihood: unusual
----
# Two designer paths still dropped what the load could not read

A form document's load is lenient: an element whose class is not registered, an attribute no member matches, or a reference that never resolves is reported and skipped, and `BOP.Deserializer` keeps it in a `BOP.UnreadContent` ("the store" below), keyed by the object instance whose element carried it. A `BOP.Serializer` handed that store writes the content back. The ordinary designer save did this. Designing a running form, and copying or cutting and pasting an element in either designer, did not.

## What was built

- **`IUnreadContentHost`** (`Interfaces.cs`): an optional interface with one member, `BOP.UnreadContent UnreadContent { get; }`. The gardener decided on 2026-12-24 not to add a member to the public `IHost`. `Host` implements it explicitly; `Host.Load` clears the store where it clears `Children` and sets it once the node is in the tree.
- **`FormDesigner.UnreadContentForDesignHost`** falls back to the host's store when the designer has none of its own for the current host. It is now `protected internal`, for `DesignerNode`. Both `RequestSave` methods already read it, so the `.dfdx` designer is covered by the same change.
- **`UnreadContent.Merge`** and **`FormDesigner.AddUnreadContent`** (internal): what a paste or a copying drag could not read is added to whichever store the save will use. With no store yet, the new one is adopted for the current host. With no design host, nothing happens.
- **`DesignerNode`**: `CopyToClipboard` (so also cut) and `CopyFromNode` hand the serializer the store; `PasteFromClipboard` and `CopyFromNode` pass the deserializer's store on.
- **Names**: `MakeNamesUnique` replaces `RecursiveGetUniqueName`. New tree nodes are named first and may not take a name an unread element elsewhere in the form has. Then each new unread element, at any depth, is renamed if its name is taken by a tree node or another unread element.

## Beyond the ticket's text

- **Typing a name.** `DesignerTree.OnAfterLabelEdit` refused a name another tree node has, but accepted one an unread element has, which writes the same duplicate. It now refuses both, with the existing error.
- **`Host.GetUniqueName` threw `OverflowException`** when a taken name ended in more digits than an `Int32` holds, so copying such an element failed. It now appends a count to the whole name. No migration note was written for this, since it only replaces an exception.

## Tests

All in `tests/UI.Tests/FormDesignerCopyNodeTest.cs`. The first four attach a real `FormDesigner` to a host loaded through `Host.Load` and assert on the text a save writes.

| Test | What it verifies |
|---|---|
| `SavingARunningFormKeepsWhatItsLoadCouldNotRead` | no edit: the attribute, and both unread elements in their original positions |
| `CopyingAnElementCopiesWhatTheLoadCouldNotReadOfIt` | the copy has them too, every `bop:name` in the document is unique, and the original keeps its names |
| `CuttingAndPastingAnElementMovesWhatTheLoadCouldNotReadOfIt` | cut then paste keeps them, under their own names; uses the machine's real clipboard |
| `RenamingAnElementToTheNameOfAnUnreadOneIsRefused` | the label-edit check; calls the protected `OnAfterLabelEdit` by reflection |
| `ANameEndingInALongNumberIsMadeUnique` | the overflow |

Each part of the fix was switched off in turn, nine switches in all, and each time the test for that part failed. The switches are gone from the tree.

`StandInDataphoria.GetService` in that fixture now returns null instead of throwing, because the property grid asks for services when a node is selected.

Run after the last code change, all passing: `dotnet build Dataphor.slnx`, then `tests/UI.Tests` with `--filter` naming `FormDesignerCopyNodeTest` (9), `FormSaveRuntimeStateTest` and `FormActivationRoundTripTest` (77 together), and `FormDocumentRoundTripTest`, `FormCustomizationSaveTest`, `FormDocumentSettingsInventoryTest` and `DataphoriaFormConstructionTest` (59 together). The migration-notes, docs-size and link checks pass.

## Known gaps

- **In a customization (`.dfdx`), a copy of an unread element that has no `bop:name` is not saved.** `Inheritance.Diff` passes over any unnamed element. Measured with a small program over `Diff` and `Merge`: the named parts of a copied container survived and its unnamed child did not. The original is unaffected. Copied tree nodes always get a name, so only unread elements are exposed. They are not given one because nothing in the designer knows whether the missing class takes a name. Recorded as a `NOTE:` on `MakeNamesUnique`; no ticket was filed, so please decide whether it deserves one.
- **A pasted reference that does not resolve is now kept.** Pasting a grid into a form that has no element of its source's name reports the reference, as before, and now also writes the attribute on save, where it used to be dropped. That matches what loading such a document does. It follows from the design and has no test.
- **References inside copied unread content** still name the original after a rename, as the ticket specified.
- **`Open(IHost)` (*Edit...*) and the `.dfdx` designer over a running form were not run.** The tests use `New(IHost)`. Both reach the same property, which was read rather than exercised.
- **Nothing was driven by hand** in the development environment.
- The naming rule now exists twice, in `Host.GetUniqueName` and `DesignerNode.GetFreeName`. They are in different assemblies, and sharing it would have meant a new public member.

## Documentation

`docs/architecture/frontend.md` is at 1,484 words by `wc -w` (limit 1,500) and `extensions-user-interface.md` at 3,952 (limit 4,000). Editing the two migration-note entries changed their keys in `tools/docs-migration-notes/pages.tsv`, which were updated. The WS6 row of the plan and the code comments that called the live designer lossy are corrected.
