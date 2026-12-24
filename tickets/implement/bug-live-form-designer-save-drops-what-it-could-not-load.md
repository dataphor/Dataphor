description: Saving a screen from the visual designer keeps the parts this installation could not read, but designing a screen that is already running still loses them, and so does copying, or cutting and pasting, a piece of a screen. Make all of these keep that content too.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Interfaces.cs, src/client/Frontend.Client/Host.cs, src/engine/Base/BOP/UnreadContent.cs, src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, docs/migration-notes/extensions-user-interface.md, docs/modernization-plan.md
difficulty: medium
repro: verified
severity: corruption
likelihood: unusual
----
# Two designer paths still drop what the load could not read

A form document's load is lenient: an element whose class is not registered, an attribute no member matches, or a reference that never resolves is reported and skipped, and `BOP.Deserializer` keeps it in a `BOP.UnreadContent` ("the store" below), keyed by the object instance whose element carried it. A `BOP.Serializer` handed that store writes the content back. The ordinary designer does this. Two paths do not.

**Decided by the gardener, 2026-12-24:** do not add a member to the public `IHost`. Use a separate, optional interface that `Host` implements and the designer tests for; a host without it keeps today's behaviour.

## Reproduced

All four gestures below were run on 2026-12-24 through a real `FormDesigner` over a host loaded with `Host.Load`, then saved through `RequestSave`. The form had a `column` named `Group` carrying `notarealattribute="surprise"` and a child `<notarealnode bop:name="Missing" caption="keep me" />`.

| Gesture | What the save wrote |
|---|---|
| live design, no edit | `Group` without the attribute and without the element |
| `CopyFromNode` (copying drag) | the copy without either |
| `CopyToClipboard` + `PasteFromClipboard` | the clipboard text itself already lacks both |
| `CutToClipboard` + `PasteFromClipboard` | both gone from the document altogether |

Two corrections to the earlier ticket text:

- **Cut and paste is a real loss, not only an incomplete copy.** It is how a user moves an element, and the original is deleted by the cut. It happens in the *ordinary* designer too, because the cut's serializer is not given the store.
- **All three live entry points are affected**, not only *Edit...*: `Dataphoria.EditForm`, `EditCopyForm` and `CustomizeForm` (`src/windows/Dataphoria/Dataphoria.cs`) reach `Open(IHost)` or `New(IHost)`. For the two that build a `CustomFormDesigner` the result is worse than an omission: `Inheritance.DiffAttrs` writes `bop:default-<name>="True"` for an attribute the ancestor has and the content has not, and a later merge deletes the attribute (`FormCustomizationSaveTest` describes this).

## Causes

- `Host.Load` (`src/client/Frontend.Client/Host.cs:144`) uses a local deserializer and discards its `UnreadContent`, so `FormDesigner.UnreadContentForDesignHost` is null for a host the client loaded.
- `DesignerNode.CopyToClipboard` and `CopyFromNode` never set `serializer.UnreadContent`; `PasteFromClipboard` and `CopyFromNode` drop `deserializer.UnreadContent`.

## Design

**The optional interface.** In `Interfaces.cs`, beside `IHost`:

```csharp
/// <summary> Implemented by a host that keeps what its last Load could not read. Optional: test for it. </summary>
public interface IUnreadContentHost
{
	/// <summary> Null when nothing was loaded through this host. </summary>
	BOP.UnreadContent UnreadContent { get; }
}
```

`Host` implements it **explicitly**, so no public property is added to a class BOP reflects over or that others derive from. `Load` clears the field where it clears `Children` and sets it from the deserializer once the load has succeeded.

**`FormDesigner.UnreadContentForDesignHost`** returns the designer's own store when it is keyed to the current design host, as now; otherwise `(DesignHost as IUnreadContentHost)?.UnreadContent`. Both `RequestSave` methods already read this property, so the live arm needs nothing else. Widen it from `protected` to `protected internal` so that `DesignerNode` can read it.

**Adding to the store.** `BOP.UnreadContent` gains `Merge(UnreadContent other)`, which adds every entry of `other` to this one. `ConditionalWeakTable` is enumerable on .NET 10. The instances being merged are always newly created, so entries for one instance need no interleaving; say so in the doc comment. `FormDesigner` gains an internal method that merges into `UnreadContentForDesignHost`, first creating a store keyed to the current host when there is none (a new form, or a host without the interface), and doing nothing when there is no design host. The existing `FormDesignerCopyNodeTest` cases run a tree with no design host, so that last case is exercised.

**`DesignerNode`.** `CopyToClipboard` and `CopyFromNode` set `serializer.UnreadContent` from the designer. `PasteFromClipboard` and `CopyFromNode` hand `deserializer.UnreadContent` to the merge method. The paste will now report the unread parts in the Errors/Warnings pane, as any load of that content does; leave that.

**Names must be made unique in the copied unread content. Do not skip this.** `RecursiveGetUniqueName` renames only nodes in the tree, so a copied unread element would keep its `bop:name` and the document would hold that name twice. Measured on 2026-12-24 with the document such a save would write:

- `Inheritance.Diff` followed by `Merge` **removes the original element from its place**: the merge finds the name elsewhere in the document and treats it as a move. In a `.dfdx`, copying would delete the ancestor's own element.
- On an installation that *does* have the class, the load reports `An item with the same key has already been added` and drops the second element.

So after the tree nodes are named, visit each new node's unread elements (`ElementsFor`, then each element with its descendants) and rename any `bop:name` that is already used by a tree node of the host (`GetNode(name)`) or by an unread element of any other node in the host's tree. Compare ignoring case. Follow `Host.GetUniqueName`'s rule: keep the name if it is free, else strip the trailing digits and count up. Collect the unread names in use by walking the host's nodes rather than by enumerating the store, which can still hold deleted nodes. A cut followed by a paste therefore keeps its name.

Apply the check the other way in the same helper: a tree node that `GetUniqueName` has just named must not take a name used by an unread element, for the same two reasons. `PlaceNewNode` shares `RecursiveGetUniqueName`, so a palette drop is covered as well.

An attribute inside copied unread content that names a renamed element is left alone, because nothing here can tell which unread attributes are references. It then refers to the original, which is what the existing `NOTE:` in `CopyFromNode` records for readable elements.

## Tests

Add to `tests/UI.Tests/FormDesignerCopyNodeTest.cs`, which has the server, session and stand-in environment. Three cases, each asserting on the saved text:

- live design with no edit keeps the attribute and the element, in its original position (first child of `Group`, before `Text`);
- `CopyFromNode` gives the copy both, and every `bop:name` in the saved document is unique;
- cut then paste keeps both, with the element still named `Missing`. This covers both clipboard methods.

What the reproduction needed, so it does not have to be found again:

- A `FormDesigner` subclass exposing `FNodesTree` and a method that calls the protected `RequestSave((DesignService)Service, buffer)`, with a `DesignBuffer` subclass (constructor arguments: the environment and a null locator) that captures `SaveData`.
- `host.Load("'" + document + "'", session.CreateForm()); host.Open(); designer.New(host);`. `Load` accepts a D4 string literal without a server call. Use `New(IHost)`, not `Open(IHost)`: the latter needs a stored document and a registration service the stand-in refuses. Both reach the same property.
- A `WindowsSession`, stand-in and designer **per case**: disposing a designer disposes its frontend session. Dispose the designer before the host, or `DetachDesignHost` throws on the missing child.
- `StandInDataphoria.GetService` must return null rather than throw: the property grid asks for services when a node is selected.

## Documentation

- `docs/architecture/frontend.md`: replace the sentence calling the live designer the exception. The page was 1,467 words by `wc -w` against a limit of 1,500, so keep the net length flat.
- `docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md`: the first row ends "One exception remains: the live designer, reached with **Design** ...". Replace it with what is now true for running forms and for copy, cut and paste. The menu items are really *Edit...*, *Edit Copy...* and *Customize...*.
- `docs/migration-notes/extensions-user-interface.md`: the `UnreadContent` row gains `Merge` and `IUnreadContentHost` (also in its `Look for` cell), and says a custom `IHost` that does not derive from `Host` should implement the interface to get this. The page was 3,935 words by `wc -w` against 4,000, so shorten the row while editing it.
- `docs/modernization-plan.md`, the WS6 row (around line 565): "The live designer is the path still lossy ..." has landed.
- In code: delete the `NOTE:` above `FormDesigner.Open(IHost)` and correct the remarks on `UnreadContentForDesignHost`, which say a client-loaded host's content is never seen.

## TODO

- Add `IUnreadContentHost`; implement it explicitly on `Host`
- Fall back to the host's store in `UnreadContentForDesignHost`
- Add `UnreadContent.Merge` and the designer's internal merge method
- Give the store to the copy, cut, paste and copying-drag paths in `DesignerNode`
- Make names unique across tree nodes and unread elements, in both directions
- Add the three test cases; confirm each fails without its part of the fix
- Update the four documents and the two code comments
- Build `Dataphor.slnx`, then run `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormDocumentSettingsInventoryTest"`
- Run `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py` and the link check from `.github/workflows/docs.yml`
