description: In the visual form designer, copying an element by dragging it onto another one appears to be broken — it reports that a class was not found instead of making the copy. The code hands the wrong object to the part that makes the copy.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerTree.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerTreeDropMenu.cs
difficulty: easy
repro: static
----
# Duplicating a designer element copies the tree row, not the form element

`DesignerNode.CopyFromNode` (`src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs:208`) makes a copy of a form element by serializing it and reading it straight back. It serializes the wrong object:

```csharp
public void CopyFromNode(DesignerNode source, DropLinePosition position)
{
    ...
    serializer.Serialize(stream, source);
```

`source` is a `DesignerNode` — a row in the designer's tree view (`DesignerNode : BaseNode`, and `BaseNode` is a Windows Forms `TreeNode`). The form element is `source.Node`. Its two siblings on the same class get this right: `CopyToClipboard` serializes `Node` and `PasteFromClipboard` reads it back.

Measured 2026-12-08 at the BOP layer, with the client's own serializer and the shipped node-type table: serializing a bare `TreeNode` produces

```xml
<treenode xmlns:bop="www.alphora.com/schemas/bop" backcolor="" forecolor="" name="" text="probe" />
```

and reading that back through the client deserializer throws `Class (treenode) not found.` — thrown rather than collected, because the failure is on the document's root element, where `ReadObject` has no enclosing loop to catch it. A `DesignerNode` would serialize as `<designernode …>` and fail the same way, so `node` is never assigned and the gesture ends in an error.

Two gestures reach it: dropping one element onto another with the drop menu's *Copy* (`DesignerTreeDropMenu.cs:28`), and a copying drag inside the tree (`DesignerTree.cs:301`). Neither has a test.

## Why it is `static` and what would confirm it

The mechanism is measured; the gesture is not. What would confirm it: a `tests/UI.Tests` case that builds a form designer over a form document the way `DataphoriaFormConstructionTest` builds its forms, takes two `DesignerNode`s out of its tree and calls `CopyFromNode` directly — it is a public method, so the reproduction does not need a real drag. The expected failure today is a `BaseException` reading `Class (designernode) not found.`; the expected result after the fix is a copy of the element, with the unique names `RecursiveGetUniqueName` gives it.

Worth checking while reproducing, because it decides whether the one-line change is the whole fix: `CopyToClipboard` sets `RemoveReferencesToObjectsNotSerialized = false` before serializing so that a copied element keeps attributes pointing at elements outside the copy (a `source=` naming a source the copy does not include), and `CopyFromNode` does not. If a copied element should keep those too, that line belongs here as well.

## Met along the way

Found while researching `bug-form-designer-save-drops-what-it-could-not-load`, which is a different defect at a different site — that one is about what a *document* save writes. Filed separately rather than folded in because the cause here is one wrong argument, not the save path.
