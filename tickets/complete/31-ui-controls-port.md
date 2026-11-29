description: The library of data-bound Windows controls - the grid, the lookup boxes, the text and date editors every Dataphor form is built from - now builds and runs on the new .NET, and the repository has its first automated tests that create those controls.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/, tests/UI.Tests/, Directory.Build.props, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, AGENTS.md, docs/migration-notes.md, docs/modernization-plan.md, tickets/backlog/debt-ws12-hygiene-later.md, tickets/backlog/bug-resource-lookup-breaks-a-subclass-in-another-assembly.md
----
# Done: the data-bound control library on .NET 10

`src/windows/DAE.Client.Controls` (assembly `Alphora.Dataphor.DAE.Client.Controls`) is an SDK-style `net10.0-windows` project in `Dataphor.slnx`, in the runtime layout's `bin` and on the coverage report's reported list, with `WFDEV006` as an error so the removed Windows Forms menu types cannot come back. `tests/UI.Tests` is the repository's first Windows user-interface test project: seven cases, no server. Both configurations build with 0 errors and every test in the suite passes.

## What landed

The implementation is `ticket(implement): ui-controls-port`; the plan's WS6 row and `AGENTS.md` carry the lasting description, and `docs/migration-notes.md` the seven entries an application or a custom C# extension could notice. In short:

- **The project**: SDK-style, explicit `Compile` (41) and `EmbeddedResource` (39) lists copied from the legacy file with each resource's `DependentUpon`, project references to `Base`, `Base.Windows`, `DAE` and `DAE.Client`, trimmed `AssemblyInfo.cs`, `app.config` deleted.
- **The menus**: 37 `WFDEV006` uses in three files replaced member for member - `ContextMenuStrip` for `ContextMenu`, `ToolStripMenuItem` for `MenuItem`, `ToolStripSeparator` for `new MenuItem("-")`, a bold caption for `DefaultItem`, `ShortcutKeys` with `ShowShortcutKeys` for `Shortcut`. `BuildContextMenu` widened to `protected`, and each control disposes the strip it built itself.
- **`WFO1000` suppressed in `Directory.Build.props`**, with the reason, because the Windows Forms designer-serialization analyzer ships at error severity and this library reports 35 of it; the reason was rewritten at review (below).
- **Three defects fixed on the way**: a file attachment could not be opened at all (`UseShellExecute`), a subclass of `DBFile` declared in another assembly could not be constructed at all, and a dead code-access-security attribute deleted.
- **Seven cases in `tests/UI.Tests`**: the 39 manifest resource names, every entry of all eight resource sets, every public concrete control constructed with its handle created, the two context menus item by item, which of the two strips a control owns, and a `ControlsException` carrying its resource text.

## Review findings

### What was checked

The implement diff was read before the handoff summary: all six source files, the project file, the three test files, the four wiring files and all four documentation files. Beyond reading:

- **The item lists against the legacy project.** The `Compile` (41), `EmbeddedResource` (39) and `DependentUpon` (6) sets were diffed programmatically against the project file as it stood before `ticket(implement): ui-controls-port`. Exact match in both directions; the only thing dropped is the deleted `app.config`.
- **The resources, by parsing them rather than grepping them.** Every `.resx` parsed as XML: entry counts 29 / 2 / 13 / 2 / 0 / 0 / 0 / 35, exactly the dictionary the test checks in, and **not one entry anywhere in the library is `binary.base64`** - so nothing here goes through the formatter the modern resource reader rejects, which is what the plan claims. Worth knowing for the next reader: a plain grep for that mimetype hits every one of these files, because the standard resx header *comment* contains the string. It is not data.
- **The `WFO1000` measurement, reproduced.** With `-p:NoWarn=` the project reports 35 distinct `error WFO1000` and does not build; with the suppression, 0.
- **The warning inventory, reproduced per file.** This project's own files carry 16 `WFDEV004`, 7 `CS0672`, 4 `WFDEV005` and nothing else, with 0 `WFDEV006`, 0 `SYSLIB0003` and 0 `WFO1000` - the handoff's figures exactly.
- **The menu conversion against every call site.** `DBFile.WndProc` and `DBImageAspect.WndProc` build the menu and then call `base.WndProc`, which is what shows an assigned `ContextMenuStrip`, so a right-click still pops the menu; `DBGrid.WndProc` marks `WM_CONTEXTMENU` handled and never calls base, so it shows both of its menus itself and there is no double-show. `Keys.Insert` cannot meet a null strip - `BuildContextMenu` runs earlier in the same method, and on focus as well.
- **The claim that `DefaultItem` had behaviour to reproduce** (it did not - see below), and the claim that `OnUpdateMenuItems` exists for an extension to use (it does).
- **The layout and the coverage manifest.** The assembly lands in `artifacts/layout/{debug,release}/bin/` in both configurations; `python tools/coverage-report/test_coverage_report.py` passes 15 tests over the changed `areas.json`.
- **The board.** The site-claim grep over `backlog`, `fix`, `plan`, `implement` and `review` found nothing else open touching these files.

### Fixed in this pass

- **A false claim in a code comment, in four places.** `MenuItem.DefaultItem` in Windows Forms only drew the caption bold; the convention it was named after - the default item being what a double-click invokes - is a shell convention Windows Forms never implemented. The comment in `DBImageAspect` justified dropping it with "ImageAspect already handles its own double-click"; grepped, nothing in `DBImageAspect` or `ImageAspect`, or anywhere in the library but `DBFile`, handles a double-click, and nothing did before. The conversion is right - a bold caption is the whole of what there was to reproduce - but the reason given for it was not, and the same wording had been copied into `docs/migration-notes.md`, the plan's WS6 row and the test's own summary. All four now say what is true.
- **The `WFO1000` rationale's central factual claim, which was wrong - while the decision it supports is right.** `Directory.Build.props` said "nothing in this repository is ever placed by that designer". Measured: five of the IDE's debug views (`src/windows/Dataphoria/Debug/*.Designer.cs`) place a `DBGrid` through the Visual Studio form designer and serialize its properties, and the library's controls carry `[ToolboxItem(true)]` precisely so that they can be. What actually makes the suppression safe is stronger than what was written: the 35 properties the analyzer names are the value-typed surface - colours, intervals, offsets, captions - and not one of them is a property those generated files serialize (`DBGrid.Source` and `DBGrid.Columns` already carry their attributes), so the designer emits exactly the code it emitted on .NET Framework, where the same attributes were missing and no analyzer said so; and answering the 35 means inventing a default value for each, where a wrong `[DefaultValue]` silently stops the designer serializing a value it should have kept. Rationale rewritten there and in the mirror of it in the project file. The suppression stands.
- **`build-globbing-cleanup` did not know about the two new uncompiled strays.** Converting this project added a fourth project with source files no project compiles, and the worst case for that work item's own ordering rule: `Design/GridColumnCollectionEditor.cs` and `Design/GridColumnsSerializer.cs` each re-declare a type another compiled file declares, so globbing them in is an immediate `CS0101` rather than a subtle failure. The project file named the item, but the item's arm in `tickets/backlog/debt-ws12-hygiene-later.md` still said "every other project's compile list matched its folder exactly". The arm now names them, as `port-server-on-net10` and `library-frontend-web-leftovers` did for their sets.
- **One clause added to a migration note.** The grid's *other* menu - the one it shows below the header - now comes from the inherited `Control.ContextMenuStrip` rather than `Control.ContextMenu`. The note covered `HeaderContextMenu` only, and an extension that set the row menu needs to move it too.

### Tests: one added, one assertion tightened, none cut

- **Added `OnlyTheContextMenuStripTheControlBuiltIsDisposedWithIt`.** Building the menu is the one piece of behaviour here that is new rather than ported, so no 3.1 behaviour characterizes it, and it was the thing the handoff asked a reviewer to check: `BuildContextMenu` guards on `ContextMenuStrip == null` while `DeinitializeContextMenu` disposes only `_ownedContextMenuStrip`. The two paths do agree, and the path where a strip is assigned from outside is not hypothetical - the IDE's five debug views take it. The case asserts a built strip is `IsDisposed` once the control is, and that an assigned strip is neither given items, nor replaced, nor disposed. Either half of the logic removed fails it.
- **Tightened one assertion.** `ShowShortcutKeys` was asserted true on every menu item; it is the `ToolStripMenuItem` default, and the product sets it only on the image control's Copy and Paste - so on ten of the twelve items the assertion was about the framework, not the conversion. It is now made only where a shortcut is expected.
- **Nothing cut.** Each of the six existing cases pins something the compiler cannot: a resource base name that is hard-coded in `Strings` and `ControlsException`, a resource set the modern reader might reject, a type that compiles and throws when constructed, the two replaced menus, and the message lookup end to end. None mocks a module this repository owns.

### Noticed, and deliberately left

- **The bold `Font` is not disposed.** One per control instance whose menu was built, and `ToolStripItem.Dispose` does not dispose an explicitly set `Font`, so it waits for finalization. Parked as a `NOTE:` at the `DBFile` site (with a pointer to it from `DBImageAspect`) saying what to do - one shared bold font per control, disposed with the strip - if font handles ever show up in a long-running client. Not tracked: the implement pass weighed it and this review agrees.
- **The 16 `WFDEV004`, 7 `CS0672` and 4 `WFDEV005` sites**, left exactly as the planning pass measured them. This review did not re-measure `Form.Closing`/`OnClosing` or `DataObject.GetData` on .NET 10 and has no evidence against either measurement; the `NOTE:` at `DBGrid.UpdateDragObject` is the record for the second.
- **`Dispose(bool)` ignores `disposing` in both controls**, so `DeinitializeContextMenu` would dispose a managed strip from a finalizer thread. That is the shape of the code it sits in - `DeinitializeImages` beside it disposes `Bitmap`s the same way - and changing the pattern is a wider change than this ticket. Left matching its neighbours rather than made inconsistent.
- **`DBGrid.cs` (6,900 lines) and `Design/Editor.cs` (2,900)** are far past any size one would choose. They are legacy files this change touches in a handful of lines each; splitting them is not a port's work and no anchor asks for it.
- **The exact resource-set entry counts will churn** whenever a message is added to one of the tables. Kept: for a port whose behaviour is the specification, a frozen baseline *is* the characterization, and the churn is one number in a file whoever adds the message is already editing.
- **The construction pass stops at the first control that fails** rather than reporting every one. Left: NUnit names the offending type in the failure, and batching the assertions would turn one real failure into a cascade to read through.

### Tripwires parked, not filed

- **A project that sets `NoWarn` outright loses the `WFO1000` suppression**, the way `src/hosts/D4Runner/D4Runner.csproj` does with its own `649`. Harmless today - that project is not `UseWindowsForms` - but the next UI project that needs a `NoWarn` of its own has to write `$(NoWarn)` into it or it will fail with 35 errors and no clue where the suppression went. `NOTE:` in `Directory.Build.props` beside the suppression.
- The implement pass's own tripwire, the `NOTE:` at `DBGrid.UpdateDragObject` recording the `DataObject.GetData` measurement, was read and is accurate. Left as is.

### One ticket filed

`tickets/backlog/bug-resource-lookup-breaks-a-subclass-in-another-assembly.md`. The `GetType().Assembly` fault the implement pass hit in `DBFile` - a class reads a file embedded in its own assembly by asking for "the assembly of this object's class", which in a subclass declared elsewhere is the wrong assembly - is a class of defect, not the three sites that were fixed. Nine more lookups do it: the Windows client's base form, two in the IDE, three in the tray configuration tool, and two each in the MSSQL and PostgreSQL devices, which are the most exposed of the set because deriving from a shipped device in a customer assembly is a supported thing to do. Every one is dormant here (nothing in this repository derives from any of them across an assembly boundary) and every one breaks a customer extension that does, on .NET Framework as much as on .NET 10.

Filed rather than fixed inline because the sites are in five projects outside this diff, four of them not yet converted. Filed as a ticket rather than as a build-time text search because one site uses the run-time class **correctly**: `CatalogStore` reads `SystemStoreCatalog.sql` from the assembly of the catalog store it was handed, and each of the three stores embeds its own copy - verified. No text search can tell the two intents apart, so the invariant has to be stated in prose and the counter-example named with it.

### What was run

Build first, both configurations, then the targeted set, then the five parts because `Directory.Build.props` is in the diff.

- `dotnet build Dataphor.slnx` and `-c Release`: **0 errors** in both. A correction for the next reader: the handoff's "0 warnings" was an incremental build with nothing to recompile. A solution build that actually compiles prints **157 warnings**, every one pre-existing and none from this diff - and this project's own files carry 16 `WFDEV004`, 7 `CS0672` and 4 `WFDEV005`, which is the handoff's own inventory. (`dotnet build -v:n` also prints each warning twice, in the build and in the summary; halve a raw grep count.)
- `dotnet test tests/UI.Tests --no-build`, Debug and Release: **7/7** in each.
- The five part commands from *Agents run the suite in parts*: **0 failed** - 843 / 269 / 210 / 72 / 52 passing with 35 / 28 / 0 / 11 / 9 skipped, matching the implement stage exactly. Nothing in them exercises this library; they are the guard that a repository-wide suppression and a new `net10.0-windows` project in the solution disturbed nothing else.
- `python tools/coverage-report/test_coverage_report.py`: 15 tests OK (`areas.json` changed).
- `python tools/docs-size-check/check_size.py`: 13 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs`: 3,784 links, 0 errors.
- **Not re-run**: `python tools/net-spike/run.py --smoke`. Nothing in this pass changes what the spike builds - the review's edits are comments, two test changes and documentation - and the implement stage measured it at this tree (five wrapped projects, `Dataphoria` 1 error, `DAE.Service.ConfigurationUtility` 1, the rest 0).

No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

## What is still not covered

Unchanged from the handoff, and all of it is on `ui-windows-client-runs`' manual checklist: opening a file attachment, the grid's drag-and-drop, the grid's two right-click menus (converted and verified by inspection only), and whether the framework delivers `Ctrl+C` and `Ctrl+V` to a `ContextMenuStrip` item. `Design/` compiles and is live but nothing opens one of its editors in a test - that is `ui-dataphoria-port`'s and `ui-dataphoria-designers`'. High-DPI is untouched (`feat-windows-client-dpi-awareness`). A `DBGrid` over a live `DataView` is `test-ui-attached-data-view`.

One thing the review found that nobody has to test, because it is a fix rather than a risk: the IDE's five debug views assign `dbGrid1.ContextMenuStrip`, while the grid read `Control.ContextMenu` and never called `base.WndProc` - so those five row menus could never have appeared. Reading `ContextMenuStrip` makes them work. It stays dormant until `ui-dataphoria-port` lands, so no migration note is owed for it.
