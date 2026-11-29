description: Make the library of data-bound Windows controls — the grid, the lookup boxes, the text and date editors every Dataphor form is built from — build and actually work on the new .NET, replacing the handful of menus that the new framework no longer supports.
prereq: ui-client-layering
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/, src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj, src/windows/DAE.Client.Controls/DBFile.cs, src/windows/DAE.Client.Controls/DBImageAspect.cs, src/windows/DAE.Client.Controls/DBGrid.cs, src/windows/DAE.Client.Controls/ToolBar.cs, src/windows/DAE.Client.Controls/Design/, Dataphor.slnx, tools/layout/Layout.csproj, docs/migration-notes.md, docs/modernization-plan.md
difficulty: hard
----
# Port the data-bound control library

Second work item of WS6, and the first that touches user-interface code. `src/windows/DAE.Client.Controls` (assembly `Alphora.Dataphor.DAE.Client.Controls`) is the control library both the Windows client and the IDE are built from: a data-aware grid, tree view, notebook, lookup box, incremental search, image aspect, file aspect, numeric and date editors, and the property editors the IDE's property grid opens. 44 source files, 23,171 lines, 8 resource files, of which `Design/` is 4,004 lines.

It compiles against `net10.0-windows` today with no errors (plan WS6, *Current state*), and none of it has been run. This item makes it a project of the solution and makes it work.

## Scope

- Convert `DAE.Client.Controls.csproj` to SDK-style `net10.0-windows` with `UseWindowsForms`, explicit `Compile` and `EmbeddedResource` lists, into `Dataphor.slnx` and into the `Bin` list of `tools/layout/Layout.csproj`.
- Replace the legacy menu types the framework no longer supports (below), then set `WFDEV006` as an error in this project so the shells cannot come back.
- Prove the resources load and the controls construct, with a test.

## What the legacy-control work actually is, measured

The plan's issue table counts about 270 references to the removed menu, toolbar and status-bar types across four projects. Measured per project and per symbol on 2026-11-28, this project holds 52 of them, and **only 43 are real**:

| Symbol | Count here | Real? |
|---|---|---|
| `ContextMenu` | 35 | yes, in three files |
| `MenuItem` | 8 | yes, in two files |
| `ToolBar` | 4 | **no** |
| `ToolBarButton` | 5 | **no** |

`ToolBar.cs` declares Dataphor's **own** `ToolBar : Control` and `ToolBarButton : Button`; neither derives from, nor mentions, the framework types of the same names. The plan's note that "Dataphor's own `ToolBar` control in `DAE.Client.Controls` needs a look first" is answered: there is no work in it, only a name collision to keep in mind while reading. The real work is in three files:

- `DBFile.cs` — builds a context menu of file operations (open, save, attach, detach) on the fly, and declares the public type `DBFileMenuItem : MenuItem` carrying the file verb.
- `DBImageAspect.cs` — the same shape for image operations, with the public type `DBImageAspectMenuItem : MenuItem`.
- `DBGrid.cs` — a public property `WinForms.ContextMenu HeaderContextMenu`, four `[Category("ContextMenu")]` attributes (harmless, they are strings) and a `ContextMenu.Show(this, point)` call in the right-click path.

The replacements are `ContextMenuStrip`, `ToolStripMenuItem` and `ToolStripMenuItem.DropDownItems`, with `ContextMenuStrip.Show(control, point)` for the explicit pop-up and the `Opening` event in place of `Popup`. Two consequences the planner must settle rather than discover:

- **Three public members change type.** `DBGrid.HeaderContextMenu` becomes `ContextMenuStrip`, and `DBFileMenuItem` and `DBImageAspectMenuItem` change base class. A custom C# extension can have used all three. Decision D16 keeps *form node* base classes and interfaces source-compatible; these are controls, not nodes, and there is no way to keep a `ContextMenu`-typed member when the type throws on construction. So they change, and `docs/migration-notes.md` records each with its replacement.
- **The menu is rebuilt per pop-up in two of the three files.** `DBFile` and `DBImageAspect` create the menu once and then re-enable items on each `Popup`; `ToolStrip` menus own their items' lifetime differently from the old ones (an item added to a second `ContextMenuStrip` is removed from the first). Settle the ownership shape once and apply it to both files rather than per site.

## What is not a problem, measured

Two of the plan's open rows are settled for this project, by measurement on 2026-11-28, and the planner should not spend the budget re-opening them:

- **Resources.** The plan's resource row ("109 `.resx` files, some with binary-serialized content (image lists)", size *unknown*) counts, across the whole tree, exactly **ten** binary-serialized entries, in seven files, every one of them an `ImageList.ImageStream`, and **none of them in this project**. The `Bitmap1`/`Color1`/`Name1` triples that a search for the binary mime type finds in dozens of files are inside the standard resx comment block, not data. Four of the ten real entries were loaded on .NET 10 from a scratch `net10.0-windows` project built with the repository's own settings: each came back as a `System.Windows.Forms.ImageListStreamer` and populated an `ImageList` with its images at 16×16, so the modern resource reader handles the one binary form this tree uses. What is left in this project's 8 resx files is strings, `System.Drawing.Icon` and `Bitmap` byte arrays, `Color`, `Point` and `Boolean` — all converter-based.
- **`Design/` compiles.** The 4,004 lines under `Design/` include `CodeDomSerializer` and `CollectionEditor` subclasses and a `ComponentDesigner`; all of those types are in the Windows Desktop framework on `net10.0-windows`, which is why the project reports no errors today. They are **not** dead design-time code to delete: Dataphoria's property grid opens `MultiLineEditor`, `PasswordEditor`, `GridColumnCollectionEditor` and `AdornExpressionDesigner` at run time (`src/windows/Dataphoria/Services/PropertyTextEditor.cs` and the form designer). They stay and must work.

`ui-client-layering` moves `ColumnNameEditor` into this project's `Design/` folder, keeping its namespace `Alphora.Dataphor.DAE.Client.Design`; eleven properties here name it with `typeof`, so that move must be in place before this item starts.

## What the planner has to settle

- **The test.** The plan asks for "a test that constructs every control". This project has 65 public types, of which about 40 are controls or components; the rest are converters, collections and event argument types. Decide what the test enumerates (reflection over the assembly's public `Control` subclasses with a parameterless constructor is the obvious rule), whether it creates a window handle for each (constructing is not enough to catch a resource or image-list failure; `CreateControl` on a form is), and where it lives. There is no Windows user-interface test project yet: `tests/DAE.Server.Tests` is `net10.0` and must stay that way, so this item creates the first `net10.0-windows` test project. Settle its name and shape here, because three later items add to it (`ui-frontend-client-port`, `ui-scriptaction-roslyn`, `test-ui-smoke`); `tests/UI.Tests` with root namespace `Alphora.Dataphor.UI.Tests` follows the naming of `tests/Common.Tests`. Two mechanics to pin: a fixture that creates controls needs a single-threaded apartment (`[Apartment(ApartmentState.STA)]`), and a new namespace outside `Alphora.Dataphor.DAE.Server.Tests` lands in the first of the five test parts by construction, which `AGENTS.md` explains and relies on.
- **The ownership shape for rebuilt context menus**, as above.
- **One more case, recorded on the WS6 umbrella and belonging here.** `test-client-server-cursors` deleted `tests/DAE.Client.Tests` and recorded what its cases intended; three of its four data-view cases need no control and are `test-client-dataview-and-provider`'s. The fourth needs this project and a message loop, so it is this item's: a `DataSource` and a `DBGrid` on a shown Windows Forms form over a `DataView`, edit a column, insert a row and post it, pumping messages between steps, then delete that row through D4 on the session, refresh the view, and assert the grid's view shows the remaining row — that is, that a control bound to a view survives each of those transitions. It is the only case in the tree that would show a data-bound control losing track of its view, which is the class of defect this whole port risks. Settle whether it lives in the same fixture as the construction pass (it needs a server, which the construction pass does not) and how a message loop is pumped from a test.
- **Whether anything else in the library touches an API that compiles and throws.** `WFDEV006` is the one the plan names and the one the build reports; the controls also use `NativeMethods`/`UnsafeNativeMethods` P/Invoke, `DBFileForm` starts a process with `Process.Start(info)` (known defect K9 is about the *nine* `Process.Start(url)` sites, and this one passes a `ProcessStartInfo`, so check whether it sets `UseShellExecute`), and `ImageAspect` and `DBImageAspect` move bitmaps through streams. A pass for `SYSLIB`, `CA1416` and `CS0618` warnings in the converted project's build output is the cheap way to find the rest; record what it reports.
- **High-DPI stays as it is today** (unaware). The plan is explicit, and a control library is where a stray `AutoScaleMode` would change it.

## Edge cases the implement ticket must carry

- `Strings.Get` and `ControlsException` look their resources up by hard-coded base name, as every assembly here does, so a renamed resource breaks every message in the library silently. Verify by raising one.
- `DBGrid.cs` alone is 6,000 lines with its own painting, column model and drag handling; it is the single riskiest file in the project and the one most likely to need a second pass under `ui-windows-client-runs`.
- `Properties/AssemblyInfo.cs` keeps only what the SDK does not generate, or the build fails with `CS0579`.
- This is the first `net10.0-windows` project to join the layout's `Bin` list. `tools/layout/Layout.csproj` carries a `NOTE:` saying what to do: switch that project to `net10.0-windows` or set `SkipGetTargetFrameworkProperties` on the reference. Prefer the second — the layout compiles against nothing (`ReferenceOutputAssembly=false`) and keeping it target-framework-neutral keeps a server-only layout possible — and say which was used and why.
- `app.config` goes, as it did for the hosts and the client.
