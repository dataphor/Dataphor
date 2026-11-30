description: Review the conversion of the development environment's project file and the rebuild of its catalog browser's right-click menus on the replacement controls.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Dataphoria.csproj, src/windows/Dataphoria/BaseTree.cs, src/windows/Dataphoria/ObjectTree/Nodes/, src/windows/Dataphoria/ObjectTree/Nodes/Menus/, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerTreeDropMenu.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerTree.cs, src/windows/Dataphoria/Properties/AssemblyInfo.cs, tests/UI.Tests/ObjectTreeMenuTest.cs, tests/UI.Tests/DataphoriaResourceTest.cs, tests/UI.Tests/DesignerRegistrationTest.cs, tests/UI.Tests/UI.Tests.csproj, Dataphor.slnx, tools/coverage-report/areas.json, tools/net-spike/README.md, AGENTS.md, docs/reference/compiler-defines.md, docs/migration-notes.md, docs/modernization-plan.md
difficulty: hard
----
# Review: the Dataphoria project conversion and the object tree's menus

First of three tickets for work item `ui-dataphoria-port` of WS6. `ui-dataphoria-layout` puts the program in the runtime layout; `ui-dataphoria-port` starts it and takes the G3 gate. Neither has run, so **nothing here has been executed as a program** — the claim under review is "it builds, and its menus are built out of the current controls", not "it works".

## What was done

**The project file.** `src/windows/Dataphoria/Dataphoria.csproj` is now an SDK-style `net10.0-windows` `WinExe` (`AssemblyName` `Dataphoria`, `RootNamespace` `Alphora.Dataphor.Dataphoria`, `StartupObject` `…Dataphoria.Program`, `ApplicationIcon` `Dataphoria.ico`), in `Dataphor.slnx` under `/windows/` and on `areas.json`'s `reported` list. It carries the legacy `Compile` and `EmbeddedResource` lists in the legacy order with only `DependentUpon` metadata kept, `DefineConstants` empty with `DEBUG;TRACE` in Debug, `WarningsAsErrors` `WFDEV006`, the five loose `external\` references with no version, the legacy nine project references plus `Server.Hosting` and all three catalog stores with `CoreWCF.NetTcp` and the ASP.NET Core framework reference, and the five `.xshd` files as `None`. `app.config`, `Properties/app.manifest` and the legacy project file are deleted; `Properties/AssemblyInfo.cs` is down to `AssemblyTitle` and `AssemblyDescription`. **`tools/layout/Layout.csproj` was deliberately not touched** — that is `ui-dataphoria-layout`'s, so the build does not yet put `Dataphoria.exe` anywhere a person can run it, and the legacy post-build event that copied the `.xshd` files to the output folder is gone with the legacy project file.

**The menu model.** `BaseNode`'s three members became four: `NodeMenu` (a lazily built `ContextMenuStrip`, refreshed on `Opening`), `GetNodeMenu()`, `UpdateNodeMenu(ContextMenuStrip)` and the new `DefaultMenuItem`. The rename is the safety net the plan asked for — every one of the 19 compiled `GetContextMenu` overrides and the one `UpdateContextMenu` override was a `CS0115` until converted. `BaseTree.OnAfterSelect` assigns the selected node's strip to the **control**, and `ExecuteDefaultMenuItem` reads `((BaseNode)SelectedNode).DefaultMenuItem` and clicks it when it is non-null and enabled.

**Counted from the diff** (19 files under `src/windows/Dataphoria`, 16 of them menu conversions): 69 `new MenuItem(` replaced, 13 of them the separator `new MenuItem("-")`; 66 `menu.MenuItems.Add(…)`; 5 `DefaultItem = true`; 8 `Shortcut.*` occurrences over 6 distinct values. The three drag-and-drop menus derive from `ContextMenuStrip`. The `#if ALLOWMANAGEUSERS` blocks in `ObjectTree/Nodes/UserNode.cs` are untouched, with a `NOTE:` saying why.

## Results

- `dotnet build Dataphor.slnx` and `dotnet build Dataphor.slnx -c Release`: **0 errors** in both, with `Dataphoria.csproj` in the solution and `WFDEV006` an error in it.
- `Dataphoria` reports **20 distinct warnings**, the same set in both configurations: 8 `CS0672` and 7 `WFDEV004` (the `Form.OnClosing`/`OnClosed` and `DataObject.GetData` overrides the plan said to leave), 1 `WFDEV005`, 2 `CS0649`, 1 `CS0168` and 1 `SYSLIB0006`. **0** `WFDEV006`, **0** `WFO1000`, **0** `NU1902` anywhere in a Release solution build.
- `tests/UI.Tests`: **137 of 137 pass**, including the 40 cases of the three new fixtures.
- `python tools/net-spike/run.py <work-dir>`: all 32 of its projects are SDK-style and build in place with 0 errors, so it now generates **no wrapper at all**.
- `python tools/docs-size-check/check_size.py`: 13 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs`: 3,798 links, 0 errors. `python tools/coverage-report/test_coverage_report.py`: 15 tests, OK.

## Tests added

| Fixture | What it verifies |
|---|---|
| `ObjectTreeMenuTest` (24 cases) | The reproduction of the removed types and the guard on the mechanical pass. One case per node class whose menu was converted — item captions in order, separator positions, each item's `ShortcutKeys`, which item is `DefaultMenuItem` and that it is the only bold one, and `Available` for the two items `DocumentListNode` hides. Plus the device node's reconciliation submenu with its four `Checked` children, the two filter toggles' initial `Checked` state, `LibraryNode.UpdateNodeMenu` over `Registered`/`Current`/`CanLoad`/`UpgradeRequired` (captions and enabled states), and the four library names it refuses to register. |
| `DataphoriaResourceTest` (7 cases) | The 25 manifest resource names against a checked-in list both ways; every entry of all 21 resource sets read (202 entries, 8 of them `ImageList.ImageStream` coming back as `ImageListStreamer`); the four images read by hard-coded manifest name; and the two message tables answering to the base names their generated designers spell. |
| `DesignerRegistrationTest` (10 cases) | The nine `ClassName` strings in `libraries/Frontend/Documents/Register.d4`'s `Designers` seed resolve through `Type.GetType(name, true)` to public concrete types implementing `IDesigner` — the catalog-data-to-code contract an assembly rename or a namespace move breaks silently. |

## Corrections to the planning measurements, all verified

The implement stage contradicted the ticket's own figures in four places. Each is recorded where it belongs; a reviewer should not trust the ticket's numbers over these.

- **The five debugger views' resource names have no `Debug.` segment.** The ticket's list said `Debug.StackView` and four siblings; the build produces `Alphora.Dataphor.Dataphoria.StackView.resources` and siblings, because `Debug\StackView.cs` and its four siblings declare their classes in `Alphora.Dataphor.Dataphoria`, not in `…Dataphoria.Debug`. That is the `DependentUpon` rule working as intended and what their designer files ask for — the folder-based convention would get it wrong. `DataphoriaResourceTest`'s remarks and the plan's WS6 resources row carry it.
- **There is a `SYSLIB0006`**, which the ticket said there was not: `Program.cs:78`, `Thread.ResetAbort()` in `HandleException`. That is **K7's one remaining site**, which K7 says belongs to this work item, and the ticket told this stage to leave K5/K7/K9 to `ui-dataphoria-port`. **Left untouched** — it is the obvious next thing a reviewer will see in the warning list, and it is not an oversight.
- **5 `DefaultItem = true` sites, not 6.** The sixth does not exist.
- **`SchemaDesigner/` has 14 uncompiled `.cs` files, not 13**, which is what `AGENTS.md`'s stray count said; the total of 26 it gives is right. Corrected in place, with a re-measurement of the whole stray set (26: 14 in `SchemaDesigner/`, 5 in `src/engine/DAE/Runtime.Data/`, 7 elsewhere).

Two documentation rows were stale in a way that would have contradicted this change, and were corrected with it: `tools/net-spike/README.md`'s `DAE.Service.ConfigurationUtility` row still said "1 error on .NET 10" (converted since `ui-config-utility`), and its "What it does" list of converted projects was missing that project and this one.

## Known gaps — what this stage did not establish

- **Nothing was run.** No part of the development environment has been started, so every run-time claim below rests on the planning measurements rather than on this change.
- **No automated case shows a shortcut key actually firing.** The planning pass measured that a `ContextMenuStrip` assigned to a control gets its items' `ShortcutKeys` processed and that all six values fire; nothing here reproduces it, because it needs a message loop and a focused tree. `ContextMenuTest`'s comment on the control library's menus says the same thing about that assembly. This belongs on `ui-dataphoria-port`'s by-hand checklist: F5 Refresh, Del Delete/Drop, F2 Edit, Ins Add, Ctrl+F2 View, F9 Execute/Show, each from the object tree and each **not** firing from a text box on the same form.
- **The non-modal `.Show` is untested.** `ContextMenu.Show` was modal and `ContextMenuStrip.Show` is not, so the statement after each of the three drag-and-drop `Show` calls now runs before the user has chosen. A `NOTE:` sits at each site and a migration-notes entry explains it, but no case exercises a drag-and-drop drop menu — that needs synthetic drag input, which `ui-windows-client-runs` already found does not reach these programs. Worth a by-hand look in `ui-dataphoria-port`: right-drag a document onto another library's Documents node, and right-drag a node in the form designer's tree.
- **`DefaultMenuItem` is null until the node's menu has been built once**, because it is set inside `GetNodeMenu`. In practice `BaseTree.OnAfterSelect` builds the menu when the node is selected and `OnMouseDown` selects the node under the cursor, so a double-click or Enter always reaches a built menu — but the invariant is implicit, and a future caller of `ExecuteDefaultMenuItem` from somewhere other than those two paths would find it null. Deliberately not papered over with a build-on-read, because the ticket asked that the enabled state be read as of the last build or opening and that the menu not be refreshed first.
- **Two nodes selected in sequence share no strip, and nothing disposes either.** 3.1's behaviour, recorded as a `NOTE:` tripwire on `BaseNode.NodeMenu` rather than fixed: `TreeNode` is not `IDisposable` and `TreeNode.Remove` is not virtual, so there is no hook. If the object tree is refreshed often enough for this to show up as handles or memory, `BaseNode` needs an explicit teardown called from wherever children are removed.
- **The `#if ALLOWMANAGEUSERS` blocks do not compile under their own define** (they call the removed `Strings.Get`). Left as they are with a `NOTE:`; `docs/reference/compiler-defines.md` now carries the switch and says the same.
- **`SchemaDesigner/`'s 16 `StatusBar` references are still there**, in 14 files no project compiles. Out of scope by the ticket; `ui-dataphoria-designers` owns them. K24 is marked fixed on the grounds that nothing compiles them, with that caveat in the row.
- The eight `CS0672` overrides were left as warnings on the ticket's instruction, which rests on `ui-controls-port`'s measurement that `Form.OnClosing`/`OnClosed` and `DataObject.GetData` behave as before, `e.Cancel` included. Not re-measured here.

## Tripwires and notes parked in the code

Each is a `NOTE:` at its site, not a ticket:

- `BaseTree.cs`, `BaseNode.NodeMenu` — nothing disposes a node's strip, and what to do if it ever costs anything.
- `ObjectTree/Nodes/DocumentListNode.cs` (two `.Show` sites) and `FormDesigner/DesignerTree/DesignerTree.cs` (one) — the modal-to-non-modal change and where an exception now surfaces.
- `ObjectTree/Nodes/UserNode.cs` — the three dead `ALLOWMANAGEUSERS` blocks and why they were not converted.

## What to look at, and what to run

Worth a second pair of eyes, in rough order of risk:

- **The 16 converted menu builders against the 3.1 originals**, item by item. `ObjectTreeMenuTest` pins what the implementer believed the menus should be; if a caption, a separator position or an `Insert` index was transcribed wrongly, the test agrees with the mistake. `git diff src/windows/Dataphoria/ObjectTree` beside the test's expectations is the check — particularly every `menu.MenuItems.Add(index, item)` → `menu.Items.Insert(index, item)`, where an off-by-one would reorder a menu silently.
- **`BaseTree.ExecuteDefaultMenuItem`, `OnDoubleClick` and `ProcessDialogKey`** — the one place the shape of the change is not mechanical.
- **The project file against `AGENTS.md`'s *Converting another project* list** and against `DAE.Service.ConfigurationUtility.csproj`: the `Compile`/`EmbeddedResource` lists (108 and 25 items) in legacy order, and the project references.
- **Whether `DataphoriaResourceTest`'s 202-entry total is the right thing to pin**, or too brittle. It is what notices a resource set quietly emptied, which is the failure mode the row exists for; the alternative is the per-set table `ControlResourceTest` and `WindowsClientResourceTest` carry.

Tests, one ring wider than the implement stage ran (which was the three filters below, then the whole of `tests/UI.Tests`):

```
dotnet build Dataphor.slnx
dotnet build Dataphor.slnx -c Release
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~ObjectTreeMenuTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~DesignerRegistrationTest"
dotnet test tests/UI.Tests --no-build
```

The whole of `tests/UI.Tests` is the right ring here: the new project reference changes that assembly's output folder, and `WindowsClientSmokeTest` and `AttachedDataViewTest` are the two cases in it that start a server. Nothing in this change touches the engine, the lexer, the parser, the compiler or the build infrastructure, so **no part commands** — and `tests/DAE.Server.Tests` is not affected except through `HostProgramTest`, which checks the runtime layout and which this change deliberately leaves alone (`ui-dataphoria-layout` adds the layout entry and that fixture's expectations with it). CI runs the full suite on the push.
