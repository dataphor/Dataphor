description: In the visual form designer, copying an element by dragging it onto another one used to fail outright and then silently lose the settings pointing at elements outside the copy; both are now fixed, so a copied grid keeps the data behind it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs
difficulty: easy
----
# Copying an element in the form designer: both arms are fixed

Both arms of the defect were one line each in `DesignerNode.CopyFromNode` (`src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs:207`), which copies a form element by serializing it and reading it straight back through the client's own serializer.

## What is in the tree

**The crash (landed in the fix stage).** The method serialized `source` — the row in the designer's tree view, a Windows Forms `TreeNode` — instead of `source.Node`, the form element that row stands for, so the deserializer threw `Class (designernode) not found.` and the copy was never made. Changed to `source.Node`.

**The lost references (this stage).** `CopyFromNode` left `serializer.RemoveReferencesToObjectsNotSerialized` at the serializer's default of `true`, so `BOP.Serializer.EndFixups` deleted every attribute naming an instance the serialization did not itself write — for a copy of one element, every attribute pointing at anything outside it. A dragged copy of a grid, a list or a text box therefore arrived unbound and with nothing reported, while the same copy made through *Copy* and *Paste* arrived bound, because `CopyToClipboard` (line 127) already sets the flag to `false`. The fix sets the flag in `CopyFromNode` too, with a comment at the site saying why. Nothing else was needed: the deserializer in this method already resolves such names against the live tree through `DeserializeFindReference` → `Node.HostNode.FindNode`.

## Tests

Both cases live in `tests/UI.Tests/FormDesignerCopyNodeTest.cs`, which drives the real `FormDesigner` over a hosted server with the `Frontend` library registered and calls `CopyFromNode` directly — the method both user gestures (the drag menu's *Copy*, and a drag with Control held) reach, so no drag and no shown window are needed.

| test | what it verifies |
| --- | --- |
| `CopyingAnElementOntoAnotherCopiesTheElement` (fix stage) | the gesture completes at all: the target gains a copy of the right element type, carrying its own settings and a fresh name, visible in the designer's tree, with nothing reported to the errors pane. Fails before the `source.Node` change with `Class (designernode) not found.` |
| `CopyingAnElementKeepsWhatItPointsAt` (this stage) | the copy keeps a setting naming an element outside it: over a form holding a source `Source1`, a grid bound to it and a sibling container, the copied grid's `Source` is the *same* `ISource` instance as the original's, and nothing is reported to the errors pane. Confirmed to fail without the fix — asserted `null` against `Source1` (run 2026-12-09 with the one line reverted). |

The new case adds `host.Children.Add(root)` rather than the first case's `root.Owner = host`, because the copy resolves the names it keeps by searching the host's tree — that is also what `FormDesigner` itself does when it loads a document.

## Validation run

`dotnet build Dataphor.slnx` — 0 errors. Then the targeted set:

```
dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~DataphoriaFormConstructionTest"
```

11 passed, 0 failed, 16 seconds. No pre-existing failures surfaced.

## Known gaps for the reviewer

**The unread-content arm is deliberately untouched.** `CopyFromNode` still loses the attributes and child elements that *this* session's load could not read, because the serializer is never handed the designer's unread-content store. That is owned by `bug-live-form-designer-save-drops-what-it-could-not-load` in `backlog/`, which names this method and needs `BOP.UnreadContent` to grow a merge.

**A copy is now not self-contained.** The kept attribute is a name resolved against the form being edited, so a user who copies an element and then moves the copy into a *different* form gets a name that resolves to nothing there. That is already true of every clipboard copy, and the alternative silently discards a setting the author wrote, so the two gestures were made to agree rather than diverge. No tripwire comment was added for this: the comment at the site states the behaviour, and the condition is a user action rather than a growth threshold.

**No migration-notes entry.** The wrong argument has been in this method since 2008 (`git log -S` lands on the pre-modernization "New coding conventions" commit), so the gesture failed the same way on .NET Framework; nothing an application contains changes and no public type or member moves. If the reviewer judges the reference arm to be a behaviour change an author needs telling about, the page for it is `docs/migration-notes/forms-and-the-windows-client.md`.

**Scope of the new test's coverage.** It pins one reference kind — a grid's `source` — not every attribute the flag affects. One case per behaviour was the call; the flag is a single switch and the serializer's fixup pass does not distinguish property kinds.
