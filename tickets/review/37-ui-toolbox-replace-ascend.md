description: The development environment's form designer could not be opened at all, because the palette you pick form elements from was built on an abandoned 2009 control whose own pictures modern .NET refuses to read. The palette is now a standard Windows list and the abandoned component is deleted.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/ToolBox/ToolBox.cs, src/windows/Dataphoria/FormDesigner/ToolBox/ToolBox.Designer.cs, src/windows/Dataphoria/Dataphoria.csproj, external/, tests/UI.Tests/DataphoriaFormConstructionTest.cs, tests/DAE.Server.Tests/HostProgramTest.cs, Directory.Build.targets, AGENTS.md, docs/architecture/third-party-code.md, docs/modernization-plan.md, docs/contributing/running-the-samples.md, tickets/plan/38-ui-dataphoria-designers.md
difficulty: medium
----
# Review: the form designer's palette, rebuilt without Ascend

Plan defect **K48** is closed. `FormDesigner`, `CustomFormDesigner` and `ToolBox` construct, the form designer opens a document, and `external/Ascend.dll`, `external/Ascend.Resources.dll` and `external/Ascend.Windows.Forms.dll` are deleted. The build is 0 errors in both the solution's default configuration and the targeted test runs below are green.

## What changed

**`ToolBox.cs` — the palette.** `Ascend.Windows.Forms.NavigationPane` and its `NavigationPanePage`s are gone, replaced by one `ListView` (`_paletteList`) whose categories are `ListViewGroup`s, as the implement ticket specified. `View = Details` with one column and `HeaderStyle = None`, because that is the only view Windows draws groups in; `ShowGroups`, `FullRowSelect`, `MultiSelect = false`, `BackColor = SystemColors.Window`, `SmallImageList = FNodesImageList`, `HideSelection = false`. `AllowDrop` is dropped: nothing in the tree handles a drop on the palette. `ClearPalette` clears `Items` **and** `Groups`; `EnsureCategory` returns the category's group, created on first use with `CollapsedState = Expanded` (the enum's `Default` means a header the user cannot collapse, so this line is what makes the headers work); `LoadPalette` sets `item.Group` and adds to the one list; `FindPaletteBarItem` is folded into `EnsureCategory`; one `ItemSelectionChanged` handler replaces one per category. Every commented-out Ascend line the rewrite made meaningless is deleted, including the `//HACK` about naming each page.

**`Dataphoria.csproj`** loses the three `<Reference>` items; the comment above the item group now says one loose reference, names `37.5-ui-editor-and-docking` as the ticket that replaces the last of them, and says where the Ascend three went.

**`DataphoriaFormConstructionTest`** loses its three entries and the `AscendImageResource` constant. The dictionary stays, empty, with rewritten `<remarks>` saying what it is for and why it is empty; the fixture's own `<summary>` now names both halves of K48. The fixture **constructs all 32 public concrete controls of the assembly and creates their window handles**, which is the characterization this re-hosting owes and it already existed.

**Comments corrected because they named the deleted binaries**: the loose-reference branch in `Directory.Build.targets` (the branch itself is untouched, as the implement ticket required — `external/ICSharpCode.TextEditor.dll` is still its subject from two projects) and `HostProgramTest.cs`'s note on what its layout case covers. Neither change is behavioural; both files' tests pass.

**Documentation**: the K48 row, the `ui-editor-and-docking` work-item row, the WS6 *Current state* paragraph, the gate G3 paragraph and the `ui-dataphoria-port` row in `docs/modernization-plan.md`; the per-binary table, the loose-reference paragraph and the opening list in `docs/architecture/third-party-code.md` (still 0 over the word cap; `tools/docs-size-check/check_size.py` and `tools/docs-link-check/check_links.py docs` both clean); the `external/` row, the runtime-layout paragraph, the converted-projects entry and the "it compiles does not mean it runs" bullet in `AGENTS.md`; and in `docs/contributing/running-the-samples.md`, the stale "the form designer does not open" sentence plus a new **What the form designer does today** section carrying the by-hand record below.

**`docs/migration-notes.md`: nothing owed, and that is deliberate.** No public type or member changed — `ToolBox`'s public surface (`SelectPaletteItem`, `PaletteItemDropped`, `SelectedPaletteItem`, `IsMultiDrop`, `GetDesignerImage`, `FrontendSession`, `NodesTree`, `StatusChanged`) is identical, and everything the rewrite touched below it was private. No D4 class name, document format, error code, contract shape, port or on-disk layout moved. The three deleted assemblies were third-party binaries that only the development environment's own palette used.

## Three defects fixed along the way, all introduced by the half-migration

These were in the `ListView` code the previous pass left behind, not in the Ascend code, so they would have survived a mechanical swap. Each is a local, obvious fix made at the site that this ticket was already rewriting.

- **Two armed items at once.** `EnsureCategory` built one `ListView` per category, each with its own selection, so picking in *Data Controls* and then in *Static Controls* left both looking picked. One list has one selection model.
- **An element could not be picked twice in a row.** After a drop the item stayed `Selected`, so clicking it again raised no `ItemSelectionChanged` and nothing re-armed. `SelectPaletteItem(null, …)` now clears the list's selection as well.
- **Picking *Pointer* did nothing.** The row is `Selected` from construction and nothing ever deselected it, so the handler it was wired to (`ItemSelectionChanged`) could not fire. It is on `Click` now, and `SelectPaletteItem` keeps the row drawn as armed exactly when no palette item is — so the two rows are never both highlighted, which is what the implement ticket asked for in both directions.

`ClearPalette` also disarms before clearing, so a reload cannot leave `DesignerTree.PaletteItem` pointing at an item that has left the list. A no-op on the disposal path, where `SetDesignHost(null, true)` has already disarmed.

## Two places this deviates from the implement ticket, both measured on screen

**Multi-drop is a bold font, not `ForeColor = Color.Blue`.** The ticket said to restore the lost feedback with `ListViewItem.ForeColor`. Built that way first and looked at it: **the blue never appears.** The armed item is also the list's selected item, and the selection highlight paints over the item's fore colour both while the list is focused (white on system blue) and while it is not (black on grey, with `HideSelection = false`). The font is not overridden, so the armed item is drawn bold while `_isMultiDrop` and at the list's own font otherwise; the two states are side by side in the by-hand record below and are plainly different. The font is built once in `InitializeGroupView` and disposed in `ToolBox.Designer.cs`'s `Dispose`, which is the only hand edit to that file.

**The one column is sized to its content, not to a constant wider than the pane.** The ticket's measurement said "one column wider than the control". A fixed width is the wrong shape here: the longest shipped class name is `SetArgumentsFromFormMainSourceAction`, about half as wide again as the palette's docked width, so any constant either clips it with nowhere left to scroll or scrolls past the end of every other row. `LoadPalette` ends with `AutoResizeColumn(0, ColumnHeaderAutoResizeStyle.ColumnContent)`. Confirmed on screen: the horizontal scrollbar now reaches the end of the longest name, where a 240-pixel column left it cut off.

## Tests

**No new test, by the implement ticket's own reasoning, and it holds.** The work is proved by *deleting* three recorded failures from `DataphoriaFormConstructionTest`, after which that fixture constructs every public concrete control of the `Dataphoria` assembly and creates its handle. A palette built from one `ListView` has no branching logic worth a test of its own, and what this change is really about — what the user sees and can do — is the by-hand pass below, not something an unattended run can assert. `debt-test-ui-smoke-dataphoria` in `tickets/backlog/` is where an automated smoke test for the IDE belongs; this ticket deliberately did not pre-empt it.

Filters run, after a full `dotnet build Dataphor.slnx` (0 errors):

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~ObjectTreeMenuTest|FullyQualifiedName~DesignerRegistrationTest"
  → 41 passed, 0 failed
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~HostProgramTest"
  → 4 passed, 0 failed
```

No pre-existing failure surfaced; `tickets/.pre-existing-error.md` was not written.

## What the by-hand pass did, step by step

Debug layout, copied to a folder outside the repository, `DATAPHOR_INSTANCE_DIRECTORY` and `DATAPHOR_ALIAS_DIRECTORY` redirected into the copy, started from a state with no alias configuration. Driven through UI Automation with real synthetic mouse and keyboard input, and read back from `PrintWindow` captures of the palette pane. Document: `Sample.Components`' `Sample01`, opened by selecting it in the Explorer pane and pressing Enter.

| Step the ticket asked for | What happened |
|---|---|
| the designer opens at all, palette showing the categories with the Pointer row above | **Yes.** No exception dialog. Four panes — node tree, node palette, properties, the form. Palette: *Pointer* row on its own, then *Non Visual* (9), *Actions* (23), *Static Controls* (11), *Data Controls* (24) — 67 entries |
| each category header collapses and expands | **Yes**, all four, both ways. Collapsed, all four reduce to their header lines |
| picking an element highlights it, and the highlight survives focus moving to the designer tree | **Yes.** Focused: system blue. Focus on the tree: grey, still drawn — which is what `HideSelection = false` buys |
| clicking a node in the tree inserts that element and the palette disarms | **Yes.** `StaticText` inserted under `SampleColumn [Column]`; palette disarmed, *Pointer* back to armed |
| shift-picking keeps the element armed across two inserts and looks different from a plain pick | **Yes.** Two `StaticText` nodes added in a row without re-picking; the armed item is bold where a plain pick is not |
| picking Pointer disarms the palette | **Yes** |
| Escape disarms the palette | **Yes**, with the palette focused. See the note below |
| the status line shows the picked element's description | **Yes.** `StaticText` → *Displays static text.*; `Column`, whose class carries no `[Description]`, clears the line, which is `SetStatus(String.Empty)` working |

Also driven, from the implement ticket's edge-case list: **a palette reload**. *Configure → Designer Libraries*, opened and closed, raises `OnFormDesignerLibrariesChanged`, which re-runs `PrepareSession` → `ClearPalette` + `LoadPalette` on every open designer. The palette came back with the same four headers and the same 67 entries — no empty header left behind, nothing outside a group.

**Nothing outside the run copy was written.** `%ProgramData%\Alphora\Dataphor` (41 files) and the repository layout's `Libraries\` (539 files) were SHA-256 identical before and after, checked file by file. The run wrote only its redirected instance and alias folders and the usual two files under `%APPDATA%\Alphora\Dataphor\4.0\`. The run copy is deleted. Closing the IDE with the designer's unsaved insertions raised the *Modified* prompt, answered **No**, and the program exited cleanly.

## For the reviewer: where to look hardest

- **`Escape` only reaches `ToolBox.ProcessDialogKey` while focus is inside the tool box.** Confirmed by hand: with focus on the designer tree, Escape does not disarm. That is how the method is routed and how the code has always been, and the implement ticket's checklist is satisfied, but it is worth a second opinion on whether that is the behaviour the item deserves — the user is normally looking at the tree when they change their mind.
- **`AutoResizeColumn` runs on every `LoadPalette`.** It is `O(items)` in a Win32 message, on 67 rows, once per designer open and once per palette reload — fine now; if an application assembly ever registers hundreds of node types this is where to look first. Recorded as a tripwire in the code comment at the call site rather than as a ticket.
- **`SelectPaletteItem` is called from `ClearPalette` now**, which is new. The argument that it is a no-op on the disposal path is in a comment at the call site and was reasoned from `FormDesigner.Dispose` calling `SetDesignHost(null, true)` first; worth checking rather than taking.
- **The category counts in the implement ticket were wrong** (19/11/6/1, counted statically from `[DesignerCategory]` attributes). What the program shows is 9/23/11/24 = 67, because the palette is built from the Frontend session's node-type table, not from a grep. Nothing depends on the numbers; said here so the next reader does not trust the old ones.

## Findings parked elsewhere, not fixed here

- **`FormDesigner` carries a dead copy of the palette's own code, and the designer's F1 help is wrong because of it.** Met as two `CS0649` warnings: `FormDesigner.cs`'s `#region Palette` (around line 490, about 100 lines) still holds `_imageIndex`, `_isMultiDrop`, `_selectedPaletteItem` and five helpers that moved into `ToolBox` when the palette did. Nothing assigns the two fields, so `FormDesigner.SelectedPaletteItem` is always null and `OnHelpRequested` (line 156) never opens help for the element the user picked. Pre-existing, at a different site, and the fix is a choice rather than a correction (delete the region and delegate, or drop the properties and ask the tool box directly), so it is **appended as an arm to `tickets/plan/38-ui-dataphoria-designers.md`**, which already claims `src/windows/Dataphoria/FormDesigner/`. That ticket's stale "the form designer still cannot open a document" bullet is corrected in the same edit.
- **`Setup/Files.wxs` still lists the three Ascend assemblies**, from `..\Deploy\Dataphor\`, a folder that does not exist in this tree. Left alone on precedent: `ui-docking-replace` left its own `WeifenLuo.WinFormsUI.Docking.dll` entry there for the same reason. The whole file is a 2015 inventory against a path the modernized build never produces, and replacing it is WS9's (`feat-ws9-installer-and-release`).
