description: Make the library of data-bound Windows controls — the grid, the lookup boxes, the text and date editors every Dataphor form is built from — build and actually work on the new .NET, replacing the pop-up menus the new framework no longer supports, and add the first automated test that creates these controls.
prereq: ui-client-layering
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj, src/windows/DAE.Client.Controls/DBFile.cs, src/windows/DAE.Client.Controls/DBImageAspect.cs, src/windows/DAE.Client.Controls/DBGrid.cs, src/windows/DAE.Client.Controls/DBFileForm.cs, src/windows/DAE.Client.Controls/NativeMethods.cs, src/windows/DAE.Client.Controls/Properties/AssemblyInfo.cs, src/windows/DAE.Client.Controls/app.config, tests/UI.Tests/, Directory.Build.props, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, AGENTS.md, docs/migration-notes.md, docs/modernization-plan.md
difficulty: hard
----
# Port the data-bound control library

Second work item of WS6 and the first that touches user-interface code. `src/windows/DAE.Client.Controls` (assembly `Alphora.Dataphor.DAE.Client.Controls`) is the control library both the Windows client and the IDE are built from: a data-aware grid, tree view, notebook, lookup box, incremental search, image aspect, file aspect, numeric and date editors, and the property editors the IDE's property grid opens at run time. 44 source files, 23,171 lines, 8 `.resx` files, of which `Design/` is 4,004 lines.

This item makes it a project of the solution, replaces the pop-up menu types the framework no longer supports, and gives the repository its first Windows user-interface test project.

**Everything below marked *measured* was measured on 2026-11-28 by the planning pass**, by compiling the unmodified sources as an SDK-style `net10.0-windows` project in a scratch folder against the repository's own `Base`, `Base.Windows`, `DAE` and `DAE.Client` projects, and by running small probe programs against the resulting assembly. Take these as facts and do not re-derive them; what is *not* marked measured is a decision or a task.

## The one thing the plan did not know: WFO1000

**Measured: converted as an ordinary SDK `UseWindowsForms` project, this library reports 35 `WFO1000` errors and does not build.** `WFO1000` is a Windows Forms SDK analyzer — *"Property 'X' does not configure the code serialization for its property content"* — and it ships at **error** severity. It fires on every public settable property of a `Component` or `Control` that carries neither `[DefaultValue]` nor `[DesignerSerializationVisibility]`: 35 of them here, across `Notebook`, `DBTextBox`, `IncrementalSearch`, `DBGrid`, `ImageAspect`, `DBImageAspect`, `DBFileForm`, `ToolBar`, `Design/Editor.cs` and four others.

The plan's *"compiles with no errors"* was measured through the net-spike, whose generated projects list `WFO1000` in `NoWarn` (`tools/net-spike/convert.py`), so the error was invisible there.

**Decision: suppress `WFO1000` in `Directory.Build.props`, with the reason, rather than annotating 35 properties.** The diagnostic exists so that the Visual Studio form designer can decide whether to emit a property into designer-generated code. Nothing here is ever placed by that designer: Dataphor builds these controls in code at run time from a form document, and `ui-client-layering` already deleted this repository's Visual Studio designer integration for exactly that reason. Annotating the properties would add 35 attributes that change nothing but which a later reader would have to interpret as meaningful. The suppression goes in `Directory.Build.props` because the repository's rule puts `NoWarn` codes there with a reason, because the analyzer only runs in `UseWindowsForms` projects so it costs the other projects nothing, and because the three UI projects that follow this one (`ui-frontend-client-port`, `ui-windows-client-port`, `ui-dataphoria-port`) all need the same thing. Measured: `<NoWarn>WFO1000</NoWarn>` takes the build from 35 errors to 0, so `NoWarn` does suppress an error-severity analyzer diagnostic.

Nothing else is suppressed. `WFDEV006` becomes an *error* in this project once the menu work lands.

## What the legacy menu work actually is

The plan's issue table counts about 270 references to the removed menu, toolbar and status-bar types across four projects. **Measured: the compiler reports 37 `WFDEV006` uses in this project, in exactly three files.** `ToolBar.cs` declares Dataphor's **own** `ToolBar : Control` and `ToolBarButton : Button`, which neither derive from nor mention the framework types of the same names: the plan's note that *"Dataphor's own `ToolBar` control in `DAE.Client.Controls` needs a look first"* is answered — there is no work in it, only a name collision to keep in mind while reading.

**Measured: all seven of the legacy types (`ContextMenu`, `MenuItem`, `MainMenu`, `ToolBar`, `ToolBarButton`, `StatusBar`, `StatusBarPanel`) throw `PlatformNotSupportedException` from their constructors on .NET 10**, and **`BuildContextMenu` on a constructed `DBFile` and on a constructed `DBImageAspect` throws it today**. That is the reproduction, and it needs no message loop: both methods are reachable from a plain test.

The three files:

- **`DBFile.cs`** — builds a pop-up menu of file operations (open, save as, load, clear) the first time one is asked for, and declares the public type `DBFileMenuItem : MenuItem`, which carries the file verb and re-computes its own enabled state.
- **`DBImageAspect.cs`** — the same shape for image operations (capture, load, save as, copy, paste, clear), with the public type `DBImageAspectMenuItem : MenuItem`.
- **`DBGrid.cs`** — a public property `WinForms.ContextMenu HeaderContextMenu`, a `ContextMenu.Show(this, point)` and a `HeaderContextMenu.Show(this, point)` in the right-click path, and four `[Category("ContextMenu")]` attributes, which are harmless strings and stay as they are.

### The replacement, member by member

| Today | Replacement |
|---|---|
| `Control.ContextMenu` (the inherited property) | `Control.ContextMenuStrip` |
| `new ContextMenu()` | `new ContextMenuStrip()` |
| `ContextMenu.MenuItems.Add(item)` | `strip.Items.Add(item)` |
| `new MenuItem("-")` | `new ToolStripSeparator()` |
| `foreach (MenuItem item in ContextMenu.MenuItems)` | `foreach (ToolStripItem item in strip.Items)` |
| `ContextMenu.Show(this, point)` | `strip.Show(this, point)` — the same client coordinates of the same control |
| `item.DefaultItem = true` | `item.Font = new Font(item.Font, FontStyle.Bold)` |
| `item.Shortcut = Shortcut.CtrlC` | `item.ShortcutKeys = Keys.Control \| Keys.C`, with `ShowShortcutKeys = true` |
| `DBFileMenuItem : MenuItem`, `DBImageAspectMenuItem : MenuItem` | `: ToolStripMenuItem` |
| `WinForms.ContextMenu HeaderContextMenu` | `WinForms.ContextMenuStrip HeaderContextMenu` |

`ToolStripMenuItem` has `Text`, `Click` and `Enabled`, so `UpdateEnabled()` is unchanged. `DefaultItem` had two effects — a bold caption and the item Windows invoked on a double-click — and only the caption is reproduced: both controls already handle their own double-click and space key (`DBFile.OnKeyDown` on `Keys.Space` calls `OpenClicked`), so nothing is lost. Put the font change at the one place each file sets it; do not invent a helper for two sites.

### The ownership shape, settled

**The ticket that asked this question assumed the menu is rebuilt per pop-up. It is not.** `BuildContextMenu()` in both files is guarded by `if (ContextMenu == null)`, so the menu and its items are built **once**, lazily, the first time the control is focused or receives `WM_CONTEXTMENU`; `UpdateMenuItems()` then re-computes each item's enabled state, and it is called from the build, from the three data-change handlers in `DBFile` and from `DBImageAspect`'s equivalents. No item is ever moved between menus, so the `ToolStrip` ownership difference the question was about (an item added to a second strip leaves the first) cannot arise.

So the shape to apply to both files, unchanged from what is there:

- One `ContextMenuStrip` per control, created lazily on first need and assigned to `this.ContextMenuStrip`, which is what makes the framework show it on a right-click exactly as `ContextMenu` did.
- Items created once, in `InternalBuildContextMenu`, which stays `protected virtual` and still raises `OnBuildContextMenu` at its end so a subclass or an extension can add items.
- `UpdateMenuItems` called from exactly the sites it is called from now. **Do not add an `Opening` handler**: it would be an improvement and a behaviour change, and this is a port.
- Dispose the strip the control created, in each control's existing `Dispose(bool disposing)` override (both files have one). `Control.Dispose` does not dispose a `ContextMenuStrip` — it is a component, not a child control — and the old code leaked its `ContextMenu` the same way; fixing it here costs one line and nothing notices, because nothing outside the control ever holds the strip.
- **Widen `BuildContextMenu` from `private` to `protected`** in both files. It is what makes the menu testable without reflection (a probe subclass in the test project calls it), it is source- and binary-compatible for every existing caller, and a custom extension subclassing `DBFile` plausibly wants it, having `InternalBuildContextMenu` and both events already. Migration notes record it as a widening.

### Three public members change type

`DBGrid.HeaderContextMenu` becomes `ContextMenuStrip`; `DBFileMenuItem` and `DBImageAspectMenuItem` change base class. **Measured: nothing in this repository names any of the three** (`HeaderContextMenu`, `DBFileMenuItem`, `DBImageAspectMenuItem`, `OnBuildContextMenu` and `OnUpdateMenuItems` appear in no file outside this project, in any of `.cs`, `.dfd`, `.dfdx`, `.d4` or `.dnt`), so only a custom C# extension outside the repository can notice. Decision D16 keeps *form node* base classes and interfaces source-compatible; these are controls, not nodes, and there is no way to keep a `ContextMenu`-typed member when the type throws on construction. So they change, and `docs/migration-notes.md` records each with its replacement.

## What is not a problem, measured

The planning pass settled five of the plan's open rows for this project. **Do not spend budget re-opening any of them.**

- **Resources load, whole.** The plan's resource row (*"109 `.resx` files, some with binary-serialized content (image lists)"*, size *unknown*) counts, across the whole tree, ten binary-serialized entries in seven files, every one an `ImageList.ImageStream`, and **none in this project**. The `Bitmap1`/`Color1`/`Name1` triples a search for the binary mime type finds in dozens of files are inside the standard resx comment block, not data. Measured on the converted assembly, every one of the eight resource sets opens and **every entry in it reads**: `ControlsException` 29 strings, `Strings` 35 strings, `Design.DesignException` 13 strings, `DBFileForm` one `Bitmap` and one `Icon`, `Design.GridColumnNameEditor` one string and one `MemberAttributes`, and `Design.MultiLineEditForm`, `Design.PasswordEdit` and `Design.TagCollectionEditor` empty. Nothing needs converting.
- **The resource names survive, and here they are.** Measured: the converted assembly carries exactly 39 manifest resources, and `Strings.Get("DBFile.Menu.OpenText")` returns `&Open`, so the hard-coded base names `Strings` and `ControlsException` look messages up by still resolve. Two names are worth knowing because they are not the file names: `Design/Editor.resx` becomes `…Controls.Design.GridColumnNameEditor.resources` and `Design/AdornExpressionDesigner.resx` becomes `…Controls.Design.TagCollectionEditor.resources`, each taking the first class in the file it is `DependentUpon`. That is the legacy rule, reproduced because `EmbeddedResourceUseDependentUponConvention` is false in `Directory.Build.props` and the `DependentUpon` metadata is copied.
- **`Design/` compiles and is live.** Its `CodeDomSerializer`, `CollectionEditor` and `ComponentDesigner` subclasses are all in the Windows Desktop framework on `net10.0-windows`; measured, `UseWindowsForms` alone resolves them and the legacy `System.Design` and `System.Drawing` references are not needed. It is **not** dead design-time code: `MultiLineEditor` is named by about twenty `[Editor]` attributes in `Frontend.Client` and `Frontend.Client.Windows`, and Dataphoria registers `Design.IPropertyTextEditorService` at start-up (`src/windows/Dataphoria/Dataphoria.cs:49`) and opens these editors from its property grid.
- **`Form.OnClosing`, `Form.OnClosed` and the `Closing`/`Closed` events still work** — 16 `WFDEV004` sites and the 7 `CS0672` sites that follow from them are noise. Measured by running a form on .NET 10: `OnClosing` and `OnClosed` are both raised, and setting `e.Cancel` in `OnClosing` still cancels the close. **Change none of them.**
- **`DataObject.GetData` still returns an in-process managed object** — the 4 `WFDEV005` sites in `DBGrid`'s column and row drag-and-drop are noise. Measured: a managed payload put into a `DataObject`, re-wrapped as `new DataObject((IDataObject)original)` the way the grid does, comes back by `GetData(Type)` and by `GetData(type.ToString())`, which is the odd form the grid uses. The obsoletion is about deserializing an untrusted clipboard or cross-process payload, which an in-process drag is not. **Change none of them**; leave a `NOTE:` at `DBGrid.UpdateDragObject` recording the measurement so the next reader does not re-open it, and put grid drag-and-drop on `ui-windows-client-runs`' manual checklist.

## Two defects met on the way, both fixed here

- **`DBFileForm.OpenFile` cannot open an attachment.** It starts the file's associated application with `Process.Start(new ProcessStartInfo(_fileName))` and never sets `UseShellExecute`, which defaulted to `true` on .NET Framework and is `false` on .NET. Measured: `Process.Start` on a document file without it throws `Win32Exception` — *"The specified executable is not a valid application for this OS platform"* — and with `UseShellExecute = true` it starts and may return `null`, which the code two lines below already handles and whose comment (*"ShellExecute does not return a process if it uses DDE…"*) shows was the intent. Fix: `info.UseShellExecute = true`. This is a tenth site of known defect K9, whose row counts nine `Process.Start(url)` sites in Dataphoria and `Frontend.Client.Windows`; add it to that row. **Deliberately no test**: the only honest reproduction launches whatever application the test machine associates with the extension, and the call site builds its `ProcessStartInfo` inline with nothing to assert against. The measurement above is the record, and opening an attachment goes on `ui-windows-client-runs`' manual checklist.
- **`NativeMethods.Utilities` carries a code-access-security `LinkDemand`.** `[SecurityPermissionAttribute(SecurityAction.LinkDemand, Flags = SecurityPermissionFlag.UnmanagedCode)]` on an `internal` class; code access security is not honoured by the runtime, which is what the 3 `SYSLIB0003` warnings say. Delete the attribute. The type is internal, so nothing outside the assembly notices and no migration note is owed. This is the small direct fix the plan's WS6 row calls *"assembly-level code-access-security attributes"*.

## The test project, settled

`tests/UI.Tests/UI.Tests.csproj`, assembly `UI.Tests`, root namespace `Alphora.Dataphor.UI.Tests` — following `tests/Common.Tests`. `net10.0-windows` with `UseWindowsForms`, the three test package references every test project has (`Microsoft.NET.Test.Sdk`, `NUnit`, `NUnit3TestAdapter`, versionless), a project reference to `DAE.Client.Controls`, in `Dataphor.slnx` under a new `/windows/` folder, out of `tools/layout/Layout.csproj` as every test project is, and on the `ignored` list in `tools/coverage-report/areas.json` because its source is under `tests/`.

Three later items add to it — `ui-frontend-client-port`, `ui-scriptaction-roslyn` and `test-ui-smoke` all name `tests/UI.Tests` in their `files:` already — so settle the shape here and leave it easy to extend.

Two mechanics:

- Every fixture that creates a control is `[Apartment(ApartmentState.STA)]`. Windows Forms requires a single-threaded apartment and NUnit's default worker thread is not one.
- The namespace must stay **outside** `Alphora.Dataphor.DAE.Server.Tests`. `AGENTS.md`'s five-part agent test split routes anything outside that namespace into its first part, which is the one command that runs the whole solution; a fixture that landed inside it with a class name in `A`–`N` would run in no part at all.

**This project does not reach a server.** The one case in the recovered set that needs one — a `DBGrid` bound to a live `DataView` — is `test-ui-attached-data-view`, which runs next (see *What this ticket does not do*).

### The cases

Six, each pinning something this ticket names.

- **`TheManifestResourceNamesAreTheLegacyOnes`** — compare `Assembly.GetManifestResourceNames()` with a checked-in list of the 39 names, asserted in both directions, so a renamed or dropped resource is a diff in this file rather than a message that silently comes back empty in a shipped form. Measured: the 39 are the 39 `EmbeddedResource` items, with the two `DependentUpon` surprises named above.
- **`EveryResourceSetReadsEveryEntry`** — for each of the eight `.resources`, build a `ResourceManager` on its base name and enumerate the whole `ResourceSet`, asserting that no entry throws. This is what catches a resource the modern reader rejects; constructing controls does not, because the only resx with binary content belongs to `DBFileForm`, which has no parameterless constructor.
- **`EveryControlConstructsAndCreatesItsHandle`** — reflect over the assembly's public, concrete `Control` subclasses, construct each one that has a public parameterless constructor, parent it to a hidden form, call `CreateControl()` and dispose it. Constructing is not enough on its own; creating the handle is what runs the paint and layout setup. Record the ones with no parameterless constructor as a named list asserted in both directions, rather than silently skipping them, so a control that loses its constructor is a diff. Measured today: 44 public concrete controls, 30 constructed and handle-created with **zero failures**, and these 14 skipped, all of them forms that require arguments — `CalendarPopup`, `DBFileForm`, `AdornColumnExpressionBrowse`, `ConstraintEdit`, `ConstraintsBrowse`, `DefaultDefinitionEditForm`, `KeyColumnDefinitionEdit`, `KeyDefinitionEdit`, `KeyDefinitionsBrowse`, `MetaDataEditForm`, `MultiLineEditForm`, `OrderColumnDefinitionEdit`, `OrderDefinitionEdit`, `OrderDefinitionsBrowse`.
- **`TheFileControlBuildsItsContextMenu`** and **`TheImageControlBuildsItsContextMenu`** — the reproduction. Through a probe subclass that calls the now-`protected` `BuildContextMenu`, assert for each control the item texts in order (including where the separators fall), which items are `DBFileMenuItem` / `DBImageAspectMenuItem`, and the enabled state `UpdateEnabled` computes for a control with no value and no data link. **Measured: both throw `PlatformNotSupportedException` before the change**, so confirm that and say so in the handoff. These two cases, not the construction pass, are what hold the menu replacement.
- **`AControlsExceptionCarriesItsMessage`** — raise one `ControlsException` in code and assert its message is the resource text rather than the missing-resource fallback. `Strings` and `ControlsException` each look their resources up by a hard-coded base name, as every assembly here does, so a renamed resource would otherwise break every message in the library silently. Measured: `Strings.Get("DBFile.Menu.OpenText")` returns `&Open` after the conversion.

## The project file

Follow *Converting another project* in `AGENTS.md`. Specifics for this one:

- `net10.0-windows`, `UseWindowsForms`, `AssemblyName` and `RootNamespace` `Alphora.Dataphor.DAE.Client.Controls`, `OutputType` `Library`.
- `DefineConstants` empty, `DEBUG;TRACE` in Debug — the legacy Release set is `SIGNASSEMBLIES` alone, which leaves nothing once signing moves to `Directory.Build.props`. Same as `DAE.Client.csproj`; copy its comment.
- Explicit `Compile` (41 items) and `EmbeddedResource` (39 items) copied from the legacy file **with each resource's `DependentUpon`**; drop the `SubType` metadata, as every converted project does.
- **Do not add `Design/GridColumnCollectionEditor.cs` or `Design/GridColumnsSerializer.cs`.** Measured: both sit on disk uncompiled, and each re-declares a type that `Design/Editor.cs` and `Design/Serializer.cs` already declare, so compiling them is `CS0101`. (`StringCollectionEditor` exists only in the stray file and is named by nothing in the tree, so it is not in the assembly today and must not become so.) Leave both files where they are; `build-globbing-cleanup` owns strays.
- `ProjectReference` to `Base`, `Base.Windows`, `DAE` and `DAE.Client`. No `System.Design`, `System.Drawing`, `System.Data` or `System.Xml` reference — measured, none is needed.
- `<WarningsAsErrors>WFDEV006</WarningsAsErrors>`, added in the same change as the menu replacement so the shells cannot come back.
- `Properties/AssemblyInfo.cs` trimmed to the header comment, `using System.Reflection;`, `AssemblyTitle` and `AssemblyDescription` — exactly the shape `src/client/DAE.Client/Properties/AssemblyInfo.cs` has, comment included. Measured: left as it is, `[assembly: AssemblyVersion("3.1.*")]` fails the build with `CS8357`. The file has a UTF-8 byte-order mark and CRLF line endings; keep both.
- Delete `app.config` (a `supportedRuntime` element for .NET Framework 4.5.2) and its `None` item, as the hosts and the client did.
- **High-DPI stays as it is today (unaware).** Add no `AutoScaleMode`, no `ApplicationHighDpiMode`, no application manifest. The plan is explicit, and a control library is where a stray setting would change it; `feat-windows-client-dpi-awareness` in `backlog/` owns improving it.

## The runtime layout

This is the first `net10.0-windows` project to join the layout's `Bin` list, and `tools/layout/Layout.csproj` carries a `NOTE:` naming the two ways out. **Take the second: `SkipGetTargetFrameworkProperties="true"` on the new `ProjectReference`.** The layout compiles against nothing (`ReferenceOutputAssembly=false`) and keeping it target-framework-neutral keeps a server-only layout possible, where switching the layout project itself to `net10.0-windows` would make assembling a layout need a Windows Desktop targeting pack for ever. Measured: the layout asks each reference for `GetDataphorLayoutItems` with that reference's `SetTargetFramework` metadata, which this flag leaves empty, and the referenced project then answers for its own single target framework — which is what is wanted. Update the `NOTE:` to say which branch was taken, why, and that the projects following this one do the same.

Also add `Alphora.Dataphor.DAE.Client.Controls` to the `reported` list in `tools/coverage-report/areas.json` (it is a shipped client assembly) and `UI.Tests` to the `ignored` list.

## Edge cases and interactions

| Case | How it is verified |
|---|---|
| A renamed or dropped manifest resource breaks every message in the library silently | `TheManifestResourceNamesAreTheLegacyOnes` and `AControlsExceptionCarriesItsMessage` |
| A resource entry the modern reader cannot read | `EveryResourceSetReadsEveryEntry` — the whole set, every entry, all eight |
| A control that no longer constructs or cannot create a handle | `EveryControlConstructsAndCreatesItsHandle` |
| A control dropping its parameterless constructor and being silently skipped | the recorded skip list, asserted in both directions |
| The menu items, their order, separators, types and enabled state | the two `…BuildsItsContextMenu` cases |
| The two strays becoming compiled and colliding | the explicit `Compile` list, and `CS0101` if it happens |
| `WFDEV006` creeping back | `WarningsAsErrors` in the project |
| `WFO1000` returning as the other UI projects convert | the suppression is in `Directory.Build.props`, not here |
| The layout reference failing because of the target framework mismatch | `dotnet build Dataphor.slnx` in both configurations, and the layout's own `.d4l` check |
| The grid's right-click path: header menu above the header height, row menu below it, both shown explicitly because `DBGrid.WndProc` marks `WM_CONTEXTMENU` handled and never calls `base.WndProc` | by inspection — the two `Show` calls keep the same control and the same client coordinates — and on `ui-windows-client-runs`' manual checklist |
| Grid column and row drag-and-drop over the obsolete `DataObject.GetData` | measured above to work; a `NOTE:` at the site, and the manual checklist |
| The `Ctrl+C` / `Ctrl+V` accelerators on the image control's menu | the test asserts the item carries `ShortcutKeys`; whether the framework delivers the keystroke to a `ContextMenuStrip` item is a run-time question nothing in this repository has ever exercised, on either framework, so it goes on `ui-windows-client-runs`' manual checklist. The clipboard work itself is in `ImageAspect.WndProc`, the base class, and is untouched |
| The net-spike still building the four UI projects that reference this one | run it; see the tasks |
| Two projects with the same project file name | `UI.Tests.csproj` is a new name, used nowhere else |

## What this ticket does not do

The fourth case of the deleted `tests/DAE.Client.Tests`, recorded on the WS6 umbrella — a `DataSource` and a `DBGrid` on a shown form over a `DataView`, editing, inserting and posting with messages pumped between the steps, then deleting the row through D4 and refreshing — needs a **server** as well as a control and a message loop, which is a different problem from everything above and the only part of this item that does. It is split out as **`test-ui-attached-data-view`**, which runs immediately after this one and depends on nothing else. Splitting it keeps this ticket to one subject and inside one agent run; the case is not dropped, and nothing else waits on it.

## TODO

### Phase 1 — the project

- Write `src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj` as SDK-style per *The project file* above, and record in a leading comment why the resource `DependentUpon` metadata matters and that the two `Design/` strays are deliberately not compiled.
- Trim `Properties/AssemblyInfo.cs`; delete `app.config` and its item.
- Add `<NoWarn>WFO1000</NoWarn>` to `Directory.Build.props` with the reason from *The one thing the plan did not know*, beside the existing warning-baseline comment, saying plainly that nothing else is suppressed and why this one is.
- Add the project to `Dataphor.slnx` in a new `/windows/` folder, to the `Bin` list of `tools/layout/Layout.csproj` with `SkipGetTargetFrameworkProperties="true"`, and to the `reported` list in `tools/coverage-report/areas.json`.
- Update the `NOTE:` at the top of `tools/layout/Layout.csproj` to record which branch was taken and why.
- `dotnet build Dataphor.slnx` and `-c Release`: 0 errors. Report the project's own warning inventory and compare it with the measured one (37 `WFDEV006`, 16 `WFDEV004`, 7 `CS0672`, 4 `WFDEV005`, 3 `SYSLIB0003`); a code that is not on that list is a finding worth a line in the handoff.

### Phase 2 — the menus and the two fixes

- Replace the legacy menu types in `DBFile.cs`, `DBImageAspect.cs` and `DBGrid.cs` per *The replacement, member by member* and *The ownership shape, settled*. Widen `BuildContextMenu` to `protected` in the two files that have it; dispose the strip in each existing `Dispose(bool)`.
- Set `info.UseShellExecute = true` in `DBFileForm.OpenFile`, with a one-line comment saying the framework default changed and that a `null` process is expected.
- Delete the `SecurityPermissionAttribute` from `NativeMethods.Utilities`.
- Add the `NOTE:` at `DBGrid.UpdateDragObject` recording the `DataObject.GetData` measurement.
- Add `<WarningsAsErrors>WFDEV006</WarningsAsErrors>` to the project. The build must now report **no** `WFDEV006`; if one survives, it is a site this ticket missed, not a code to exempt.

### Phase 3 — the test project

- Create `tests/UI.Tests` per *The test project, settled*, and add it to `Dataphor.slnx` under `/tests/` and to `areas.json`'s `ignored` list.
- Write the six cases. Confirm the two menu cases fail before Phase 2 and pass after, and say so in the handoff.
- Run them: `dotnet test tests/UI.Tests --no-build`. These are the tests this ticket adds; per `tickets/rules/10-dataphor.md` also run the existing tests covering what the diff touches — nothing in `tests/DAE.Server.Tests` compiles against this library, so the targeted set is this project plus, because `Directory.Build.props` changed, one wider pass. Name the filters used.
- Because `Directory.Build.props` changed, run the five part commands from *Agents run the suite in parts* in `AGENTS.md`. Say so in the handoff.

### Phase 4 — the record

- `python tools/net-spike/run.py <work-dir> --smoke` (work dir outside the repository; the scratchpad will do). The spike now builds this project in place rather than wrapping it. Record what the four UI projects that reference it report; `PATCHES` is empty, so there is no spike entry to remove.
- `docs/migration-notes.md`: `DBGrid.HeaderContextMenu`'s new type; `DBFileMenuItem` and `DBImageAspectMenuItem`'s new base class, each with the member mapping an extension needs (`Text`, `Click`, `Enabled` carry over; `DefaultItem` and `Shortcut` do not, and what replaces them); `BuildContextMenu` widened to `protected` on both controls.
- `docs/modernization-plan.md`, WS6: mark `ui-controls-port` done with what it found — the `WFO1000` discovery and the decision, the measured 37 `WFDEV006` sites in three files, the `ToolBar` name-collision answer, the three public members that changed, and the five open rows the planning pass closed (resources, `Design/`, `WFDEV004`, `WFDEV005`, high-DPI). Correct the issue table's resource row for this project and its *"compiles with no errors"* claim, which was measured with `WFO1000` suppressed. Add the `DBFileForm` site to the K9 row and narrow the K24 row to the three projects left.
- `AGENTS.md`: add the project to *Converted so far*; update the spike's expected counts, which currently say `DAE.Client.Controls` reports 0 errors as a wrapper; note `UI.Tests` where the test projects are described, with its `STA` requirement and why its namespace stays out of `Alphora.Dataphor.DAE.Server.Tests`.
- If any architecture text is owed, it goes on the page under `docs/architecture/` that owns the Windows client, never in the short root `docs/architecture.md`, and `python tools/docs-size-check/check_size.py` runs after. Then `python tools/docs-link-check/check_links.py docs`.
