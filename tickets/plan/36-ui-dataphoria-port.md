description: Build the development environment — the application the product's own developers use to browse the catalog, write and run scripts, and design forms — on the new .NET, and get its object browser and script editor working; this is the half of the phase gate that is not the client.
prereq: ui-windows-client-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Dataphoria.csproj, src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/Program.cs, src/windows/Dataphoria/BaseTree.cs, src/windows/Dataphoria/ObjectTree/, src/windows/Dataphoria/TextEditor/, src/windows/Dataphoria/TextEditor/ScriptExecutor.cs, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/Services/, Dataphor.slnx, tools/layout/Layout.csproj, docs/migration-notes.md, docs/modernization-plan.md
difficulty: hard
----
# Port Dataphoria and make the object tree and script editor work

Work item `ui-dataphoria-port` of WS6, and the second half of **gate G3** ("samples run end to end in the .NET 10 Windows client; **Dataphoria opens, edits and executes**"). `src/windows/Dataphoria` (assembly and executable `Dataphoria`, 123 files, 28,520 lines, 22 resource files) is the integrated development environment: a docked shell around an object tree over the server's catalog, a D4 script editor with execution and result panes, a form designer, a schema designer, a debugger, a query analyzer and a set of property editors.

**Done when** Dataphoria builds from `Dataphor.slnx`, starts, connects, shows the object tree, and opens, edits, saves and executes a D4 script with its results. The form designer, schema designer, debugger and analyzer are the next item (`ui-dataphoria-designers`); this one must not leave them *more* broken than it found them, and should say what state they are in.

## Where the work is, measured

Measured per file on 2026-11-28. Dataphoria holds **182 of the 267** references to the removed menu, toolbar and status-bar types that a name search finds across the tree — by far the largest concentration, and the reason this item is *hard*. They are not spread thin:

| Where | Types | Count | What it is |
|---|---|---|---|
| `ObjectTree/Nodes/*.cs`, excluding `Menus/` | `ContextMenu`, `MenuItem` | 137 | every catalog node's right-click menu |
| `BaseTree.cs` | `ContextMenu`, `MenuItem` | 12 | the tree that shows the selected node's menu |
| `ObjectTree/Nodes/Menus/*.cs` | `MenuItem` | 10 | drag-and-drop target menus |
| `FormDesigner/DesignerTree/DesignerTreeDropMenu.cs` | `MenuItem` | 5 | the form designer's drop menu |
| `SchemaDesigner/DesignerControl.cs`, `EditorControl.cs` | `StatusBar`, `StatusBarPanel` | 16 | the schema designer's status bars |
| `TextEditor/TextEditor.cs`, `BaseForm.cs` | `StatusBar` | 1 each | one reference each |

The rows sum to 182 exactly.

`Dataphoria.cs` and `Dataphoria.Designer.cs` — the shell's own menu bar, toolbar and status bar — hold **none**: the main window is already built from the current controls. So the legacy-control work is the object tree's menu model plus two status bars, not a rewrite of the application's chrome.

**The one compile error the project reports today is the head of that work.** `BaseTree.cs:119` declares `public override ContextMenu ContextMenu` on a `TreeNode` subclass; `TreeNode.ContextMenu` is not there to override on .NET 10, which is the `CS0115` the plan records. The object tree's whole menu model hangs off it: `BaseNode.ContextMenu` builds its menu lazily through a virtual `GetContextMenu()`, subscribes to `Popup` to refresh it through a virtual `UpdateContextMenu(menu)`, and the tree assigns the selected node's menu to itself on selection. `TreeNode.ContextMenuStrip` exists but is a plain property, so the override-based model has to become something else — a virtual `GetContextMenuStrip()` whose result is assigned, with `Opening` in place of `Popup`. **Settle that shape once, in the planning pass, and apply it mechanically to all thirteen node classes**: this is the single decision that determines whether 145 of these references are a mechanical edit or thirteen separate judgement calls.

## Known defects fixed here

- **K5, the IDE's half.** `TextEditor/ScriptExecutor.cs:91` runs `new AsyncStopHandler(AsyncStop).BeginInvoke(…)`; `Delegate.BeginInvoke` is unsupported on modern .NET and throws. WS2 fixed the three engine sites by starting a long-running task per script and keeping the old behaviour, and `ui-client-layering` removed the fourth (dead) site; this is the fifth and the only one left. The plan's K5 row names `ScriptExecutor` explicitly and the defect's status for the IDE is `static` — the planning pass should look at what `AsyncStop` does (it stops a running server process from a background thread while the editor's own thread waits) before choosing between a task, a thread, and the existing `ScriptExecutionUtility` machinery in `DAE.Client`.
- **K7, second site.** `Program.cs:78` tests for `ThreadAbortException` and calls `Thread.ResetAbort()`. Nothing in the tree calls `Thread.Abort()` and `Thread.Abort` is unsupported, so the handler is unreachable: delete it, as `ui-frontend-client-port` does for the first site.
- **K9, seven of the nine sites.** `AboutForm.cs` (three) and `Dataphoria.cs` (four: lines 1548, 1596, 1601 and 1606 - re-counted 2026-11-29 by `ui-windows-client-assembly`'s review, which found this bullet and the plan's K9 row disagreeing with the code) call `System.Diagnostics.Process.Start` with a URL or a document path; on modern .NET that needs `UseShellExecute = true` or it throws. One of them, `Dataphoria.cs:1548`, starts a *file* the user asked to open, so it is the one whose behaviour needs thinking about rather than a flag.

## The service-host registration, which Dataphoria cannot start without

`ui-client-layering` replaced `DAE.Client`'s reference to the hosting assembly with a factory call. Dataphoria is the application that most needs it installed: on a machine with no alias configuration, `Dataphoria.cs:320` creates an `InProcessAlias` and `InProcessAlias.IsEmbedded` defaults to **false**, so the IDE's own first-run alias is a *non-embedded* in-process alias — a full server with network endpoints inside the IDE's process. Without

```csharp
DataphorServiceHostFactory.BuildCall = () => new DataphorServiceHost();
```

in start-up, that connection raises `ClientException` 121137 and the IDE cannot connect at all on a fresh machine. The project therefore also needs the direct `CoreWCF.NetTcp` package reference and `<FrameworkReference Include="Microsoft.AspNetCore.App" />` that the package-audit measurement in `protocol-corewcf-host` requires of any project receiving that package, or restore reports `NU1902`, which `AGENTS.md` forbids suppressing. A first run on a machine with no configuration — which creates the instance, creates the alias, starts the in-process server and connects — is part of this item's verification, not an afterthought.

## The third-party binaries: port against them, do not replace them here

Measured 2026-11-28 on a scratch `net10.0-windows` project built with the repository's settings:

- `external/ICSharpCode.TextEditor.dll` (the script editor's control, 20 files here use it) **works**: `TextEditorControl` constructs, parents onto a shown form and creates its window handle, and `HighlightingManager.Manager` initialises.
- `external/WeifenLuo.WinFormsUI.Docking.dll` 2.2 (the docking shell, 8 files here) **works**: `DockPanel` constructs and fills a shown form.
- `external/Ascend.Windows.Forms.dll` is **broken**: `NavigationPane`'s constructor throws `System.NotSupportedException: BinaryFormatter serialization and deserialization are disabled within this application`. Its only use is the form designer's tool box (`FormDesigner/ToolBox/ToolBox.cs`, one `using`), which starting the IDE does not construct.

So this item ports against all three as they are, and `ui-editor-and-docking` replaces them afterwards with both the client and the IDE building and running — the only state in which that swap can be verified. The planning pass should confirm that nothing on the start-up path constructs `NavigationPane`; if it does, the Ascend replacement has to move ahead of this item.

## Edge cases the implement tickets must carry

- **This is 28,520 lines and 182 control references; it will not fit one agent run.** Cut it: the project file and the chrome first (builds and starts), then the object tree's menu model, then the script editor and execution. Chain them with `prereq:`, and keep the slug `ui-dataphoria-port` on whichever ticket finishes the work item.
- **Resources.** 22 resource files; five carry a binary-serialized entry and all eight such entries are `ImageList` image streams — `Dataphoria.resx` (1), `FormDesigner/FormDesigner.resx` (3), `FormDesigner/ToolBox/ToolBox.resx` (2, and that file belongs to the designer items), `TextEditor/TextEditor.resx` (1) and `TextEditor/D4CompletionDataProvider.resx` (1); eight of the ten such entries in the whole tree are in this project. Three of them were loaded on .NET 10 in the measurement and came back as `ImageListStreamer` with their images; the form is supported. The rest of the 22 files is strings, icons, bitmaps, colours and points.
- **`Services/PropertyTextEditor.cs` reads `EditorDocumentTypeAttribute` by reflection** to choose the editor language for a property — the attribute `ui-client-layering` keeps in `DAE.Client` for exactly this reason. It is the live run-time use of the "design-time" attributes, and it must keep working.
- **The property grid opens the control library's editors at run time** (`MultiLineEditor`, `PasswordEditor`, `GridColumnCollectionEditor`, `ColumnNameEditor`, `AdornExpressionDesigner`). `ui-controls-port` keeps them; this is the application that proves they work.
- **`ObjectTree/Nodes/*` drives the server through D4.** Every node's menu runs catalog statements; a menu refactor that changes *when* `UpdateContextMenu` runs changes when those statements run. Keep the lazy-build-then-refresh behaviour, or say what changed and why.
- **Dataphoria holds two engines in one process** whenever its alias is in-process, which is the situation `bug-object-id-counter-is-process-wide` was found in and the plan calls out by name. Both were fixed; this item is where that fix is first exercised by the application that provoked it.
- **The debugger's editor bookmarks** (`Debug/BreakpointBookmark.cs`, `CurrentLineBookmark.cs`, `DebugBookmark.cs`) are built on the text editor's bookmark model. They belong to `ui-dataphoria-designers`, but they compile here, so the editor replacement in between must keep that API or that item grows.
- **Keep high-DPI unaware**, and delete `app.config` after reading what it said.
- **The layout.** Add `Dataphoria` to the `Bin` list of `tools/layout/Layout.csproj`, following whatever `ui-controls-port` settled for a `net10.0-windows` project there.
- **Tests.** The project rule for this repository asks for a characterization test from a ticket that re-hosts a subsystem. What is testable here without driving a window is narrow — the object-tree menu model is the candidate (build a node's menu and assert its items and their enabled state, which is also what a mistake in the mechanical pass would break) — and the rest is the by-hand pass this item's gate describes. Settle which, and say honestly in the handoff what is covered by a test, what by the gate pass, and what by neither.
