description: Designing a screen that is already running, and copying or cutting and pasting a piece of a screen, now keep the parts this installation could not read, as an ordinary save in the visual designer already did.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Interfaces.cs, src/client/Frontend.Client/Host.cs, src/engine/Base/BOP/UnreadContent.cs, src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerTree.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, docs/migration-notes/extensions-user-interface.md
difficulty: medium
repro: verified
severity: corruption
likelihood: unusual
----
# Two designer paths dropped what the load could not read

A form document's load is lenient: an element whose class is not registered, an attribute no member matches, or a reference that never resolves is reported and skipped, and `BOP.Deserializer` keeps it in a `BOP.UnreadContent`, keyed by the object instance whose element carried it. A `BOP.Serializer` handed that store writes the content back. The ordinary designer save did this; designing a running form, and copying or cutting and pasting an element in either designer, did not.

## What was built

- `IUnreadContentHost`, an optional interface beside `IHost`, through which `Host` gives the designer what `Host.Load` could not read. `IHost` itself is unchanged.
- `FormDesigner.UnreadContentForDesignHost` falls back to the host's store. Both `RequestSave` methods read it, so the `.dfdx` designer is covered too.
- `UnreadContent.Merge` and `FormDesigner.AddUnreadContent`: what a paste or a copying drag could not read joins the store the save will use.
- `DesignerNode.MakeNamesUnique`: after a copy or paste no name is in the form twice, counting the names of unread elements at any depth. Typing a name an unread element has is refused.
- `Host.GetUniqueName` no longer throws `OverflowException` for a name ending in more digits than an `Int32` holds.

## Known limits

- In a customization (`.dfdx`), a copy of an unread element that has no `bop:name` is not saved; the original is unaffected. See the findings.
- A reference inside copied unread content still names the original after a rename.
- Nothing was driven by hand in the development environment, and `Open(IHost)` (*Edit...*) was read rather than run. It attaches the host through the same `SetDesignHost` as `New(IHost)`, which the tests use.

## Review findings

**Checked.** The implement diff before the handoff; `Serializer`, `Deserializer` and `Inheritance` where they meet the store; both designers' open, new, load and save paths; every caller of `CreateSerializer`, `CreateDeserializer` and `GetUniqueName`; the drag, clipboard, palette and label-edit paths; the changed documentation and other mentions of the live designer under `docs/`.

**Correctness: no defect found.** Specific suspicions that were followed and cleared:

- A drag between two designer windows would read the wrong designer's store, but cannot happen: only the tree a drag began in answers which positions are allowed.
- The property grid cannot bypass the new name check, because `Node.Name` is not browsable.
- The serializer writes copies of the unread elements, so renaming one in a copy cannot change the original.
- A pasted store never shares an instance with the form's, so `Merge` cannot meet its documented exception here.
- An unread attribute gives way to one the user has since set, so a kept unresolved reference cannot produce a duplicate attribute.

**Fixed here (minor).**

- *Unverified contract.* The `.dfdx` designer over a running form was claimed and never run, and it is the path where the defect does most harm. Added `CustomizingARunningFormKeepsWhatItsLoadCouldNotRead`, which customizes a running form, copies an element, saves, and merges the difference back. With the host fallback switched off it fails, and the saved difference then holds `bop:default-notarealattribute="True"`, an instruction to delete the attribute from every later load. With the fix it passes. `SaveRunningForm` was split so that both designers share its setup and teardown.
- *Documentation.* `saving-in-the-designer.md` referred in three places to a **Design** command that does not exist; the commands are *Edit...*, *Edit Copy...* and *Customize...*. Reworded. `docs/architecture/frontend.md` now names the test that holds the live-designer rule.

**Major: none, so no ticket was filed.**

**Decided: the unnamed unread copy in a customization gets no ticket.** A `.dfdx` identifies every element by `bop:name`, so no unnamed element can be recorded in one, read or unread; this is a limit of the format that predates this work. Reaching it takes a missing class, a hand-written element with no name and a copy made in a customization, and the original survives. Inventing a name could add one to a class that takes none. It stays as the `NOTE:` on `DesignerNode.MakeNamesUnique`.

**Tripwires: none added.** The naming rule exists in both `Host.GetUniqueName` and `DesignerNode.GetFreeName`; that is acceptable, since sharing it would need a new public member, and the comment on the second names the first.

**Existing tests.** The five the implementer added each pin a separate behaviour and none was cut.

**Run, all passing.** `dotnet build Dataphor.slnx` (0 errors), then once after the last code change:

- `tests/UI.Tests`, 292 cases: the `Form*`, `Dataphoria*`, `Designer*`, `Frontend*` and `NodeType*` fixtures with `ClipboardActionTest`, `ObjectTreeMenuTest`, `WindowsClientSmokeTest`, `DebuggerPauseWaitTest` and `AttachedDataViewTest`. These are the designer, the client's form loading and the other users of the clipboard and a hosted server.
- `tests/DAE.Server.Tests`, 108 cases: `FormCustomizationTest`, `FormDocumentCorpusTest`, `FrontendClientTypesTest`, `ClientFileNamesTest`, for form documents and the client's public types.
- `tests/Common.Tests`, 5 cases: `PersistedValueCultureTest`, for the BOP serializer.
- The documentation size, migration-notes and link checks.
