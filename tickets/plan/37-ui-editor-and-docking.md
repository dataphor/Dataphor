description: Replace three abandoned third-party user-interface components that the development environment and the client still carry as checked-in binaries from around 2009 — the code editor, the window docking framework, and one side-panel control that is now broken outright.
prereq: ui-dataphoria-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: external/ICSharpCode.TextEditor.dll, external/WeifenLuo.WinFormsUI.Docking.dll, external/Ascend.dll, external/Ascend.Resources.dll, external/Ascend.Windows.Forms.dll, src/windows/Dataphoria/Dataphoria.csproj, src/windows/Dataphoria/TextEditor/, src/windows/Dataphoria/Debug/, src/windows/Dataphoria/FormDesigner/ToolBox/ToolBox.cs, src/windows/Frontend.Client.Windows/TextEditor/, src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj, Directory.Packages.props, docs/migration-notes.md, docs/modernization-plan.md
difficulty: hard
----
# Replace the three checked-in user-interface binaries

Work item `ui-editor-and-docking` of WS6. Three third-party components are checked into `external/` as .NET Framework assemblies with no source and no upstream support:

| Binary | What it is | Used by | State on .NET 10 |
|---|---|---|---|
| `ICSharpCode.TextEditor.dll` | the code editor control (syntax highlighting, folding, completion, bookmarks) | 18 files in Dataphoria, 2 in `Frontend.Client.Windows` | **works** |
| `WeifenLuo.WinFormsUI.Docking.dll` 2.2 | the docking window framework the IDE's shell is built from | 8 files in Dataphoria | **works** |
| `Ascend.dll`, `Ascend.Resources.dll`, `Ascend.Windows.Forms.dll` 1.0 | a side-panel ("navigation pane") control | 1 file in Dataphoria | **broken** |

The state column was measured on 2026-11-28 by referencing each binary from a scratch `net10.0-windows` project built with this repository's settings and constructing its controls, parenting them onto a shown form:

- `ICSharpCode.TextEditor.TextEditorControl` constructs, parents, creates its window handle and takes text; `ICSharpCode.TextEditor.Document.HighlightingManager.Manager` initialises.
- `WeifenLuo.WinFormsUI.Docking.DockPanel` constructs and fills a shown form.
- `Ascend.Windows.Forms.NavigationPane`'s constructor throws `System.NotSupportedException: BinaryFormatter serialization and deserialization are disabled within this application` — it deserializes a resource of its own while constructing. `NavigationPanePage` constructs; the pane does not. BinaryFormatter is gone from .NET 9 and later and `AGENTS.md` forbids the suppressions that would bring it back, so this control cannot be made to work.

**So the three are not one job with one urgency.** Ascend *must* be replaced or the form designer's tool box cannot exist; the other two are a maintenance decision the plan has already taken, for good reasons that are not run-time failure: they are unsupported binaries nobody can patch, they are what a future framework upgrade will break next, and they are the last binary dependencies in the Windows build. The planning pass should consider cutting Ascend out as its own ticket ahead of the other two, because `ui-dataphoria-designers` is blocked on it and nothing is blocked on the other two.

## Ascend: what has to be replaced

`src/windows/Dataphoria/FormDesigner/ToolBox/ToolBox.cs` is the form designer's palette: a column of collapsible category groups, each holding a list of draggable element items, above a fixed "Pointer" row. Ascend supplies only the outer container — `NavigationPane` and `NavigationPanePage` — and the file is already half-migrated: the item lists inside each page are the framework's own `ListView` (with the Ascend `GroupView` calls left behind as comments), and the "Pointer" row is a one-item `ListView` already. What is needed is a standard container that stacks named, collapsible pages: a `TabControl`, a stack of `GroupBox`es in a scrolling panel, or a single `ListView` in `ListViewGroup` mode. The plan says "replace the single Ascend use with a standard control", and the choice should be made on what the designer's palette actually needs rather than on fidelity to Ascend's look.

`PaletteItem` and the drag-and-drop contract between the palette and `FormDesigner/DesignerTree` are Dataphoria's own and stay; the planner should check what `PaletteItem.ListView` and the commented-out `ButtonView`/`SelectedTextColor` lines imply about the selected-item appearance before deciding, so the replacement does not silently lose the "which element am I about to drop" feedback.

After the replacement, delete all three `Ascend*.dll` files from `external/`.

## The editor: evaluate before choosing, and settle the licence

The editor is used far more deeply than the other two, and the usage is what constrains the replacement. Across the 20 consuming files the project depends on: the `TextEditorControl` and its `TextArea` and `IDocument`; `HighlightingManager` with Dataphor's own D4 syntax definition; the completion-window machinery (`ICompletionDataProvider`, `ICompletionData` — `TextEditor/D4CompletionData.cs`, `D4CompletionDataProvider.cs`); the `IEditAction` model, which Dataphoria extends with seven block-navigation actions (`TextEditor/BlockActions/`); and the bookmark model, on which the debugger's breakpoint and current-line markers are built (`Debug/BreakpointBookmark.cs`, `CurrentLineBookmark.cs`, `DebugBookmark.cs`). `Frontend.Client.Windows` uses a much smaller part of it for its two bound text-edit controls.

The plan's instruction is to "replace the editor binary with a maintained source or package build of the same control (API-compatible forks exist) — evaluate before choosing". Two things the evaluation must produce, not just an opinion:

- **Which of those five areas the candidate keeps.** A fork that drops the edit-action model or the bookmark model turns this item into a rewrite of the block actions and the debugger's markers, and that changes its size by a lot.
- **Its licence, recorded beside the reference.** This repository is public and BSD-licensed; the SharpDevelop editor has shipped under more than one licence over its life, and forks differ. If the only maintained candidate is under a licence the owner has to accept — a copyleft licence, or vendoring source under one — that is **not an agent's decision**: route it to `blocked/` with the candidates, their licences and a recommendation, and let the owner choose. Do not vendor source whose licence has not been established.

**Two things this paragraph used to list are already gone** (`ui-windows-client-port`, 2026-11-29): the `PublishFile Include="ICSharpCode.TextEditor"` item in `src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj` went with the whole ClickOnce published-file list when that project became SDK-style, and `Frontend.Client.Windows` no longer declares a version for the binary at all - its reference is a bare `<Reference Include="ICSharpCode.TextEditor">` with a `HintPath`. So the only declared version left to retire is Dataphoria's `3.2.1.6466`, and `src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj` has nothing in it for this item to change.

What *is* new to clean up: the binary now reaches the runtime layout's `bin\`. `GetDataphorLayoutItems` in `Directory.Build.targets` grew a branch that returns a project's loose-reference copy-local files, because `WindowsClient.exe` ships in `bin\` and its `.deps.json` names this file. If the replacement is a NuGet package, that branch stops matching anything once the other two `external/` binaries follow, and whoever removes the last loose reference should delete it rather than leave a rule with no subject.

## The docking framework

DockPanel Suite has a current NuGet package, which is the plan's answer. The upgrade from 2.2 is not a reference swap: the 3.x line changed how a dock panel is skinned (themes replaced the skin model), and the IDE sets its appearance in `Dataphoria.Designer.cs` and `TextEditor/TextEditor.Designer.cs`. The eight consuming files use `DockPanel`, `DockContent`, `DockState` and the persistence of the layout; the planner should establish whether the IDE saves and restores a dock layout (and where), because a layout file written by 2.2 and read by 3.x is a compatibility surface for anyone upgrading an existing installation, even though the file lives in user state rather than in the product.

## Edge cases the implement tickets must carry

- **Both consumers build and run when this item starts**, which is the reason it comes after `ui-windows-client-port` and `ui-dataphoria-port` rather than before them as the plan's prerequisite column has it. A replacement of a user-interface control can only be verified by running the application that hosts it, and neither application ran until those items landed. Say this in the handoff so the plan's table can be corrected.
- **The D4 syntax definition** that `HighlightingManager` loads is Dataphor's own; find where it lives (an embedded resource or a file in the IDE's folder) before changing editors, and keep it working. Syntax highlighting silently reverting to plain text is the kind of regression nobody writes a test for.
- **The debugger's markers and the breakpoint gutter** are the deepest coupling to the editor and the one most likely to need `ui-dataphoria-designers` to be re-run; coordinate with that item rather than leaving it to discover the change.
- **`Frontend.Client.Windows`'s two editor controls are a shipped node type** (`texteditor` in the node-type table) that an application's forms can name. Whatever replaces the editor must keep that node working and keep its public surface source-compatible, per decision D16, or the change goes in `docs/migration-notes.md` with its replacement.
- **After each replacement, set `WFDEV006` as an error in the project** if `ui-controls-port`'s and `ui-dataphoria-port`'s passes have not already, and delete the retired binary from `external/` in the same commit as the reference change, so the tree never carries both.
- **A new package reference goes in `Directory.Packages.props`** with its version and, where the choice was between candidates, a comment saying which and why — the repository's convention for a pinned dependency.
- **Tests.** The repository's rule asks for a characterization test from a ticket that re-hosts a subsystem, and the honest answer here is mostly "by hand": these are controls. What *can* be pinned cheaply is the D4 highlighting definition loading and a completion provider returning items for a known prefix, both of which are logic rather than painting. Settle that, and be explicit in the handoff about what only the by-hand pass covers.
