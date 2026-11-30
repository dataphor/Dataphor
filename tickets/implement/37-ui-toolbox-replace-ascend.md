description: The development environment's form designer cannot be opened at all, because the palette you pick elements from is built on an abandoned 2009 control whose own pictures modern .NET refuses to read. Rebuild the palette out of a standard Windows list and delete the abandoned component.
prereq: ui-dataphoria-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/ToolBox/ToolBox.cs, src/windows/Dataphoria/FormDesigner/ToolBox/ToolBox.Designer.cs, src/windows/Dataphoria/FormDesigner/PaletteItem.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerTree.cs, src/windows/Dataphoria/Dataphoria.csproj, external/Ascend.dll, external/Ascend.Resources.dll, external/Ascend.Windows.Forms.dll, tests/UI.Tests/DataphoriaFormConstructionTest.cs, docs/architecture/third-party-code.md, docs/modernization-plan.md
difficulty: medium
----
# Rebuild the form designer's palette without Ascend

The Ascend half of `ui-editor-and-docking`, split out ahead of the code-editor half because it is the live failure and because `ui-dataphoria-designers` is blocked on it. The docking half landed separately as `ui-docking-replace`; the code editor is `37.5-ui-editor-and-docking`, which keeps the work item's slug and finishes it.

## What is broken

`src/windows/Dataphoria/FormDesigner/ToolBox/ToolBox.cs` is the form designer's palette: the column you pick a form element from before clicking where it should go. Its outer container is `Ascend.Windows.Forms.NavigationPane`, from a 2009 control suite checked into `external/` with no source and no upstream. Three of `Ascend.Windows.Forms.dll`'s image resources are BinaryFormatter payloads, and .NET 9 and later refuse to deserialize one: `NavigationPaneRender`'s constructor reads `NavigationPaneChevron`, so constructing the pane throws `NotSupportedException`, *BinaryFormatter serialization and deserialization are disabled within this application*. Nothing in the Dataphor source can fix that - the data is inside a binary this tree does not build. This is the open half of plan defect **K48**; the fixed half was the docking library, where the same defect in 23 image resources kept the development environment from opening a window at all.

Three public types of the `Dataphoria` assembly therefore cannot be constructed: `ToolBox`, which builds the pane; `FormDesigner`, whose `InitializeDocking` builds the tool box; and `CustomFormDesigner`, which derives from `FormDesigner`. `DataphoriaFormConstructionTest` in `tests/UI.Tests` records all three against the substring their failure must carry, asserted in both directions, so **this ticket's work makes that test fail** with "recorded as still failing but now constructs" until the three entries are removed. That is deliberate: it is how the fix is proved rather than assumed. By hand, the failure is met by double-clicking a form document in the Explorer pane, which raises the development environment's exception dialog with that text and leaves the program usable.

The file is already half-migrated and Ascend supplies only the outer container. Each category's item list is already a framework `ListView` (the Ascend `GroupView` calls are left behind as comments), and the fixed "Pointer" row is already a one-item `ListView`. What has to be replaced is `NavigationPane` and `NavigationPanePage`, and nothing else.

## The design: one grouped list, not a stack of lists

**Replace the pane and its pages with a single `ListView` whose categories are `ListViewGroup`s.** Not a `TabControl` and not a stack of collapsible `GroupBox`es. The reasons, in order of weight:

- **It is the smallest change that is also a net simplification.** `PaletteItem` already derives from `ListViewItem` (`FormDesigner/PaletteItem.cs`) and the per-category lists already carry `SmallImageList = FNodesImageList` and the `ItemSelectionChanged` handler. Moving to one list deletes the per-category control creation rather than replacing it with something else; no new container type enters the program.
- **It fixes a real defect the half-migration introduced.** `EnsureCategory` creates one `ListView` per category today, and each keeps its own selection, so after picking an item in *Data Controls* and then one in *Static Controls* both still look picked. A single list has one selection model, so the palette can only ever show one armed item.
- **Tabs do not fit.** The palette is a 163-pixel-wide docked column and the category names are `Data Controls`, `Static Controls`, `Non Visual`, `Actions` and the `Strings.UnspecifiedCategory` fallback (counted from `[DesignerCategory]` on the node classes: 19, 11, 6 and 1 types). A tab strip of those names in that width wraps or scrolls; a group header does not. The set is not fixed, either - an application's own node assembly can introduce a category - so the container must take an arbitrary number of them gracefully.

**Measured on .NET 10 on 2026-11-29, so do not re-derive it:** a `ListView` with `View = View.Details`, one column wider than the control, `HeaderStyle = ColumnHeaderStyle.None` and `ShowGroups = true`, in a 167-pixel-wide client area, lays out one row per item at increasing Y with a group header above each run - which is the shape the palette wants - and `ListViewGroup.CollapsedState = Collapsed` round-trips. **`View.List` will not do**: Windows does not draw groups in that view, and `View.List` is what the code uses today. A `ListViewItem` subclass carries `Group` like any other item, so `PaletteItem` needs no change.

### The member-by-member mapping

| Today | After |
|---|---|
| field `NavigationPane _paletteGroupBar` | field `ListView _paletteList` |
| field `ListView _pointerGroupView` | unchanged |
| `InitializeGroupView` builds the pane, docks it `Fill`, and the pointer list `Top` | same shape, building the one list instead of the pane |
| `ClearPalette` → `NavigationPages.Clear()` | `Items.Clear()` **and** `Groups.Clear()` - both, or a reload leaves empty headers behind |
| `EnsureCategory(string)` returns the category's `ListView` | returns the category's `ListViewGroup` (find by header, `String.Compare(..., true)` as `FindPaletteBarItem` does today) |
| `LoadPalette` → `category.Items.Add(item)` | `item.Group = group; _paletteList.Items.Add(item);` |
| `FindPaletteBarItem(string)` returns `NavigationPanePage` | returns `ListViewGroup`, or fold it into `EnsureCategory` |
| one `LView_ItemSelectionChanged` per category list | one handler on the one list; the cast `(PaletteItem)args.Item` is unchanged |
| the `//HACK` comment about naming each `NavigationPanePage` | delete it with the pane; it was about Ascend's own bookkeeping |

Settings the new list needs, each for a reason: `Dock = DockStyle.Fill`, `BorderStyle = BorderStyle.None`, `MultiSelect = false`, `FullRowSelect = true`, `SmallImageList = FNodesImageList`, `BackColor = SystemColors.Window` (the pane was `SystemColors.Control`; a list is a list), and **`HideSelection = false`**, which is load-bearing - see below. Drop `AllowDrop`: the pane carried it, nothing in the tree handles a drop on the palette, and the commented-out block in `FormDesigner.InitializeDocking` that also sets it is dead legacy code from an earlier control suite.

### Keep the "which element am I about to drop" feedback

The commented-out `ButtonView`/`SelectedTextColor` lines in `SelectPaletteItem` were that feedback, and the half-migration lost it. It matters more than it looks, because **the palette is not a drag source**. `DesignerTree.WndProc` intercepts `WM_LBUTTONDOWN` while `DesignerTree.PaletteItem` is non-null and inserts the node there (`DesignerTree.cs:192`): the gesture is *pick in the palette, then click in the tree*, so the palette's highlight is the only thing telling the user that the next click will insert something. Two concrete requirements:

- **`HideSelection = false`.** `SelectPaletteItem` ends with `NodesTree.Select()`, so the palette loses focus the instant an item is picked, and a `ListView` with the default `HideSelection = true` stops drawing the highlight when it is not focused. `FormDesigner` already sets exactly this on `FNodesTree` for the same reason. (The selection *model* survives either way - measured - so what is at stake is whether the user can see it; confirm on screen.)
- **Multi-drop is distinguishable.** Shift-picking an item sets `_isMultiDrop`, which keeps the item armed across drops; the old code showed that as `Color.Blue` against `Color.Navy`. Restore it with `ListViewItem.ForeColor` on the selected item - blue while `_isMultiDrop`, reset to the list's default when the item is deselected in the `else` branch and in `SelectPaletteItem(null, …)` - and delete the commented-out Ascend lines rather than leaving them.

## Edge cases & interactions

- **Reloading the palette.** `ClearPalette` then `LoadPalette` runs whenever the designer's Frontend session changes. Clearing items without clearing groups leaves empty headers; clearing groups without clearing items leaves items in no group, which Windows shows in a synthesized "default" group. Verified by inspection of both calls plus one by-hand reload.
- **A category that arrives with no items**, or one that arrives after the first load (an application assembly registering a node type late). `EnsureCategory` is called per node type while loading, so a group is only created when something goes in it; keep that property rather than pre-creating the four known categories.
- **An item in a collapsed group.** Reading `ListViewItem.Bounds` for an item whose group is collapsed throws `ArgumentOutOfRangeException` (met while measuring). Nothing in `ToolBox` reads `Bounds`, so this is handled by *not* introducing a read; if you add one, guard it.
- **The "Pointer" row stays a separate one-item list** docked `Top` with `FPointerImageList`. It is a different image list and a different gesture (it disarms the palette), and `FPointerGroupView_ItemSelectionChanged` already calls `SelectPaletteItem(null, false)`. Its own selection is independent of the palette list's, which is correct: picking Pointer must clear the palette, and picking a palette item should leave Pointer unhighlighted. Check both directions by hand.
- **`FNodesImageList` index 0 is the reserved default image** (`GetDesignerImage` returns 0 when a node type has no `DesignerImageAttribute` or its image fails to load). Unchanged by this work; do not renumber the image list.
- **Collapsible group headers need visual styles.** `Program.cs` calls `Application.EnableVisualStyles()`, so the program has them. A test process does not necessarily, so `DataphoriaFormConstructionTest` proves construction only - the collapse gesture is a by-hand check.
- **`WFDEV006` is already an error in `Dataphoria.csproj`**, so a legacy menu, toolbar or status-bar type cannot come back in this file. Nothing to add.
- **Deleting the three assemblies changes the runtime layout.** `Dataphoria.exe`'s `.deps.json` names them today and `GetDataphorLayoutItems`' loose-reference branch in `Directory.Build.targets` is what puts them in `bin/`. **Leave that branch alone**: `external/ICSharpCode.TextEditor.dll` is still its subject from two projects, and `37.5-ui-editor-and-docking` is the ticket that deletes it, once no project has a loose reference left. The comment at the branch already says so. `HostProgramTest`'s layout case compares by file name over whatever the dependency file names, so it needs no change either way.

## Tests

No new test. This ticket's work is proved by **deleting** three entries from `_typesWhoseConstructionStillFails` in `tests/UI.Tests/DataphoriaFormConstructionTest.cs`, after which that fixture constructs all 32 public concrete controls of the `Dataphoria` assembly and creates their window handles - which is the characterization this re-hosting owes, and it already exists. Remove the `AscendImageResource` constant with its last use and rewrite the `<remarks>` on the dictionary so it no longer describes a defect that is gone. A palette built from one `ListView` has no branching logic worth a test of its own; what cannot be tested is what the user sees, which is why the by-hand list below is part of the work rather than optional.

## By hand, out of a copy of the runtime layout

Start `Dataphoria.exe` the way `ui-dataphoria-port` did (a copy of `artifacts/layout/<config>/`, with `DATAPHOR_INSTANCE_DIRECTORY` pointing at a temporary folder so the machine's instance list is untouched), connect, and open a form document from the Explorer pane. Report each of these in the handoff:

- the designer opens at all, with the palette column showing the categories and the Pointer row above them;
- each category header collapses and expands;
- picking an element highlights it and the highlight stays visible after focus moves to the designer tree;
- clicking a node in the tree inserts that element and the palette disarms;
- shift-picking keeps the element armed across two inserts and looks different from a plain pick;
- picking Pointer disarms the palette;
- Escape disarms the palette (`ProcessDialogKey`);
- the status line shows the picked element's description (`SetStatus`).

## TODO

- Rewrite `InitializeGroupView`, `ClearPalette`, `EnsureCategory`, `FindPaletteBarItem` and `LoadPalette` in `ToolBox.cs` against one grouped `ListView`; delete the `using Ascend.Windows.Forms;` and every commented-out Ascend line the rewrite makes meaningless.
- Restore the picked-item feedback: `HideSelection = false`, and `ForeColor` for multi-drop in `SelectPaletteItem`.
- Delete the three `<Reference>` items for `Ascend`, `Ascend.Resources` and `Ascend.Windows.Forms` from `src/windows/Dataphoria/Dataphoria.csproj` and correct the comment above the item group, which describes four remaining loose references and will then describe one.
- Delete `external/Ascend.dll`, `external/Ascend.Resources.dll` and `external/Ascend.Windows.Forms.dll` in the same commit as the reference change, so the tree never carries both.
- Drop the three entries and the `AscendImageResource` constant from `tests/UI.Tests/DataphoriaFormConstructionTest.cs` and rewrite the dictionary's `<remarks>`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~ObjectTreeMenuTest|FullyQualifiedName~DesignerRegistrationTest"` and `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~HostProgramTest"`. Name the filters in the handoff.
- Do the by-hand pass above and report what each step did.
- Update the K48 row in `docs/modernization-plan.md` to closed, the `ui-editor-and-docking` work-item row to say the Ascend half has landed and what is left, and the WS6 *Current state* paragraph where it says the form designer cannot be constructed.
- Update `docs/architecture/third-party-code.md`: drop the three Ascend rows from the per-binary table, say `external/` now holds only the code editor, and leave the loose-reference paragraph pointing at `37.5-ui-editor-and-docking` as the ticket that can delete the branch.
- Update the `external/` row of the `AGENTS.md` layout table and the "it compiles does not mean it runs" bullet, whose live example is the Ascend pane.
- `docs/migration-notes.md`: nothing is owed. No public type, member, D4 class name, document format or setting changes - the palette is internal to the development environment - so say so in the handoff rather than adding an empty entry.
