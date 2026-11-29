description: Review the port of the client-neutral user-interface layer and the WPF scheduling controls to the new .NET, together with the new tests that hold the shipped list of form-element names to the classes behind it.
prereq: ui-controls-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Frontend.Client.csproj, src/client/Frontend.Client/Pipe.cs, src/client/Frontend.Client/ScriptAction.cs, src/client/Frontend.Client/Serializer.cs, src/client/Frontend.Client/Properties/AssemblyInfo.cs, src/windows/Frontend.Client.WPF/Frontend.Client.WPF.csproj, src/windows/Frontend.Client.WPF/Properties/AssemblyInfo.cs, tests/Frontend.Client.WPF.Tests/Frontend.Client.WPF.Tests.csproj, tests/Frontend.Client.WPF.Tests/Window1.xaml, tests/Frontend.Client.WPF.Tests/Properties/AssemblyInfo.cs, tests/UI.Tests/NodeTypeRegistrationTest.cs, tests/UI.Tests/FrontendClientResourceTest.cs, tests/UI.Tests/UI.Tests.csproj, libraries/Frontend/Documents/Windows.NodeTypes.dnt, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
# Review: the client-neutral Frontend layer and the WPF scheduling controls on .NET 10

Third work item of WS6, implemented. `src/client/Frontend.Client` (assembly `Alphora.Dataphor.Frontend.Client`) and `src/windows/Frontend.Client.WPF` (assembly `Alphora.Dataphor.Frontend.Client.WPF`) are now SDK-style `net10.0-windows` projects in `Dataphor.slnx`, in the runtime layout's `bin` and on the coverage report's reported list. The hand-driven WPF scheduler program under `tests/` is converted too and has lost its fifteen-year-old third-party binary.

## What changed

**The two project conversions.** `Frontend.Client.csproj` is `net10.0-windows` with `UseWindowsForms`, explicit `Compile` and `EmbeddedResource` lists (32 source files, 2 resources - every `.cs` beside the project is compiled, no strays), constants set outright, no `app.config`, and the legacy `System.Web` reference gone. `Frontend.Client.WPF.csproj` is `net10.0-windows` with `UseWPF`, its single `Page` (`Themes\Generic.xaml`) listed explicitly because `EnableDefaultItems` is false repository-wide. Both `Properties\AssemblyInfo.cs` files keep only `AssemblyTitle`, `AssemblyDescription`, and for the WPF one `ComVisible` and `ThemeInfo`. Both are in the layout's Bin list with `SkipGetTargetFrameworkProperties="true"`, as `DAE.Client.Controls` is.

**The dependency on the control library is gone.** The three `[Editor(typeof(…MultiLineEditor), typeof(UITypeEditor))]` attributes in `ScriptAction.cs` (lines 86, 134, 494) now name the editor by string, exactly as the twenty-odd attributes in `Action.cs`, `Data.cs`, `DataAction.cs` and `FormAction.cs` have always done, and the `DAE.Client.Controls` project reference is removed. The three comments in `ElementInterfaces.cs` noting duplicated enumerations are left alone, as the ticket said.

**K7's first site.** The `catch (ThreadAbortException)` block in `Pipe.ProcessAsync` is deleted. A `<remarks>` on that method records why there is no replacement: nothing in the tree calls `Thread.Abort`, `Thread.Abort` is itself unsupported on .NET 10 so the exception cannot be raised, and a request is already cancelled through `StopProcess` on the server. The other two sites (the IDE, the tray configuration utility) belong to their own items.

**The WPF scheduler program.** SDK-style `net10.0-windows` with `UseWPF`, in `Dataphor.slnx` with a comment there and a longer one at the top of its project file saying it is a program a person runs. `Custom:DatePicker` is now the in-box `DatePicker` and the `Custom` XML namespace is gone; `tests/Frontend.Client.WPF.Tests/WPFToolkit.dll` and both `app.config` files are deleted. Confirmed: `dotnet test` on that project runs nothing and exits 0, and `dotnet test Dataphor.slnx` lists only `Common.Tests`, `UI.Tests` and `DAE.Server.Tests` as test assemblies.

## Three things the ticket got wrong, with the measurements

**The node-type typo was harmless, so there is no migration note for it.** The ticket said `helpaction` "has never been registered" (`repro: static`). Measured 2026-11-29 by loading the pre-fix and post-fix documents through the client's own `NodeTypeTable`: both give `Count=70`, `Contains("helpaction")=true` and `GetClassType("helpaction")=Alphora.Dataphor.Frontend.Client.HelpAction`. The reason is in `Serializer.cs`: `InternalLoad` iterates `node.Elements()` and reads each child's `name` attribute **without ever looking at the child's element name**, so `<notetype name="helpaction"/>` registered the node type exactly as `<nodetype>` would. The tag is corrected anyway - it is plainly a mistake and the new test guards the next one - but nothing an application can observe changed, so writing the migration-notes entry the ticket asked for would have been a false note to application authors. The measurement is recorded as a `NOTE:` at the reader in `Serializer.cs` and in the plan's WS6 row. **If you disagree, the entry to add is in "Forms and the Windows client".**

**`Frontend.Client` does use a Windows Forms type.** The ticket said it uses none ("no `using System.Windows.Forms` anywhere"). `Timer.cs` has `using WinForms=System.Windows.Forms;` and wraps `System.Windows.Forms.Timer` - which is what the `timer` node type is. The conclusion is unchanged (`UseWindowsForms`, `net10.0-windows`) but the project-file comment now names the real reason as well as `System.Drawing`.

**The entry counts are 26 and 44, not 26 and 43.** The document has 70 entries after the fix: 26 in `Alphora.Dataphor.Frontend.Client` and 44 in `Alphora.Dataphor.Frontend.Client.Windows`. The ticket's 69 counted only `nodetype` tags (25 + 44) and then said "26 of the 69" and "the other 43". It also put `helpaction` in the Windows namespace; it is in the client-neutral one, which is why the typo is this item's to guard rather than `ui-windows-client-port`'s.

## One defect met on the way

`Pipe.LoadFromCache` called `stream.Read(data, 0, length)` and ignored the return value (compiler diagnostic CA2022, the only warning the converted project reported). A short read left the tail of the buffer zeroed and handed `DataValue.FromPhysical` a silently truncated row. It now calls `ReadExactly`, so a short cache entry throws `EndOfStreamException`, which the caller's existing `catch` already turns into a reload from the server. **No test**: the reproduction needs a fake `IDocumentCache` and an `IServerProcess` to reach a private method, which is the wrong layer for a one-line wrong-API-call fix that the compiler itself diagnoses.

## Tests added

In `tests/UI.Tests` (all existing cases there still pass):

- **`NodeTypeRegistrationTest.TheShippedTableIsSpelledTheWayItReads`** - reads `libraries/Frontend/Documents/Windows.NodeTypes.dnt` from the repository, wraps it in the `<nodetypes>` root that `Frontend.GetNodeTypes` supplies (each `.dnt` is a fragment with no root of its own), and asserts: every top-level element is `namespace` with a name and an assembly, **every element inside one is spelled `nodetype`** and carries a non-empty name, the 26 client-neutral names match a checked-in list in document order, and the Windows namespace has 44. This is the reproduction for the typo: against the pre-fix document it fails with `Extra: < "notetype", ... >`; against the fixed one it passes (verified both ways).
- **`NodeTypeRegistrationTest.EveryClientNeutralNodeTypeResolvesToANode`** - loads the whole table through the client's own `NodeTypeTable`, asserts `Count == 70` (which also proves no duplicate name, since the reader's `Add` would throw), and for each of the 26 client-neutral names asserts the entry's namespace and assembly, that `GetClassType` returns a public concrete type in that namespace and assembly implementing `INode`, and that BOP's deserializer could construct it - constructing it for real where there is a parameterless constructor, and checking the named constructor exists where `[PublishDefaultConstructor]` carries a signature (`ShowFormAction` is the only one, and it has both).
- **`FrontendClientResourceTest.TheManifestResourceNamesAreTheLegacyOnes`** and **`.AClientExceptionCarriesItsMessage`** - the same guard `ControlResourceTest` is for the control library, one assembly over: the two manifest names are the legacy ones, and a `ClientException` carries its resource text rather than the missing-resource fallback. Nothing about `Strings.resources` beyond its name, because that resource set is **empty** - no data entries, no generated members, no use anywhere in the assembly.

Nothing for the two project conversions, the deleted `System.Web` reference or the attribute-form change: the build and the compiler check those.

`UI.Tests.csproj` gains a project reference to `Frontend.Client` and an `AssemblyMetadata` item recording the repository root, the same item and for the same reason as `DAE.Server.Tests` has.

## The deserialize-every-form pass moved, and why

The plan's table gave this item "deserialize every repository form in a test". It is now `ui-windows-client-port`'s, and the plan says so in three places (the WS6 table rows for both items and the L5 remark in the Frontend-server section). A form document's root element is `interface`, which the table maps to `forminterface` in `Alphora.Dataphor.Frontend.Client.Windows` - 44 of the 70 entries, every visual element among them, are in that assembly, which this item does not convert. `NodeTypeRegistrationTest` is the half of that intent that does not need the Windows client, and it is where the typo surfaced; extending it to the Windows namespace is part of that item too.

## What was run

Build: `dotnet build Dataphor.slnx` and `-c Release`, both full rebuilds, **0 errors**. `dotnet restore Dataphor.slnx`: no audit warning. `Frontend.Client` reports **no warning of its own** after the `ReadExactly` fix; `Frontend.Client.WPF` and the WPF program report **0 warnings**. Neither new project reported a single `WFO1000` - the control library's 35 were its own, which is worth knowing for the two UI projects still to come.

Tests:
- `dotnet test tests/UI.Tests --filter "FullyQualifiedName~NodeTypeRegistrationTest"` (2 passed), then the whole project (12 passed).
- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~FrontendClientTypesTest|FullyQualifiedName~FrontendDerivationGoldenTest"` - 110 passed.
- The solution-wide part command from AGENTS.md (`dotnet test Dataphor.slnx --no-build -- "NUnit.Where=class !~ … || class =~ …[^A-N]"`), because this change adds a project to the solution and two to the layout: Common.Tests 18, UI.Tests 12, DAE.Server.Tests 843 passed / 35 skipped, 3 m 32 s. The 35 skips are the recorded ones that need a live database server.
- `python tools/docs-size-check/check_size.py` (13 files, 0 over) and `python tools/docs-link-check/check_links.py docs` (3784 links, 0 errors).
- `python tools/net-spike/run.py <work-dir>`: the spike now builds `Frontend.Client` and `Frontend.Client.WPF` in place, leaving three wrapped - `Frontend.Client.Windows` 0 errors, `Dataphoria` 1 (`BaseTree.cs`), `DAE.Service.ConfigurationUtility` 1 (`NotifyIcon.ContextMenu`). No `PATCHES` entry to remove; that list is empty.
- The layout carries `Alphora.Dataphor.Frontend.Client.dll` and `Alphora.Dataphor.Frontend.Client.WPF.dll` in `bin`, and `Libraries/Frontend/Documents/Windows.NodeTypes.dnt` with 70 `nodetype` entries and no `notetype`. Note for the reviewer: `Frontend.d4l` lists only the assembly, so the layout's `.d4l` check does **not** guard the documents reaching the layout; this was confirmed by looking at the assembled folder, not by a test.

## The WPF scheduler program, started by hand

It starts, and the controls draw. The first two screen captures came back with a blank client area, which turned out to be the capture (this session reads a stale desktop buffer) and not the program: driving `Window1` from a diagnostic harness showed the full visual tree laid out - `ScheduleWeek` with both `ScheduleTimeBar`s, the `NonMouseWheelScrollViewer`, the scroll bar, the `DatePicker` and the Clear `Button`, all `Visible` with real sizes - and rendering the window's own content with `RenderTargetBitmap` produced the week: the date picker on 11/29/2009 with the Clear button, the day headers (Sunday 11/29, Monday 11/30, Tuesday 12/1), the Adrian Lewis / Karen Bolton group columns under each day, the 8am/9am/10am time bars on both sides, the yellow shift bands, and the appointments "Do thing1" (selected, with its thicker border), "Ride high" and "Go to … the stuff" in their slots. **This is the first evidence that any Frontend control runs on .NET 10.** The diagnostic harness was scratch and is deleted; a reviewer who wants to see it should just start `artifacts/bin/Frontend.Client.WPF.Tests/debug/Frontend.Client.WPF.Tests.exe` and look.

Measured and not a problem: the run prints `System.Windows.Data Error: 25` ("Both 'ItemTemplate' and 'ItemTemplateSelector' are set; 'ItemTemplateSelector' will be ignored") for `ScheduleDay` and `ScheduleAppointment`. Neither the controls nor the program set a template *selector* anywhere (grepped), so nothing is being lost - it is WPF reporting against a framework default. Don't chase it.

## Known gaps, and what to look at hardest

- **Neither assembly has been run in a real client.** The WPF controls are shown to draw; the client-neutral node classes are shown to construct and resolve. Nothing has deserialized a form, opened a session or executed an action - that is `ui-windows-client-port` and `ui-windows-client-runs`.
- **K8 stands and is now `verified`.** `ScriptAction` still compiles C# and Visual Basic through `System.CodeDom`; measured 2026-11-28, the providers and `CompilerParameters` compile with no package reference and no warning on `net10.0-windows` with `UseWindowsForms`, and `CompileAssemblyFromSource` throws `System.PlatformNotSupportedException: Operation is not supported on this platform.` at run time. `ui-scriptaction-roslyn` owns it; nothing here tried to fix it.
- **The `[Editor]` attribute change is not covered by a test**, by design - `TypeDescriptor` resolves the two forms identically, and the only thing that reads them is Dataphoria's property grid, which does not run. If you want certainty cheaply, `TypeDescriptor.GetProperties(typeof(ScriptAction))["Script"].GetEditor(typeof(UITypeEditor))` in `UI.Tests` would do it, and `DAE.Client.Controls` is already referenced there. Judge whether it pays.
- **`NodeTypeRegistrationTest` checks names, not behaviour.** It says the 26 client-neutral element names resolve to constructible nodes; it says nothing about whether a constructed node *works*.
- **The checked-in list of 26 names duplicates the document.** That is deliberate - it makes a rename as well as a deletion a diff - but it is a second place to edit when a node type is legitimately added. The Windows half is a count for the same reason in reverse.
- **For `ui-windows-client-port`, recorded here so it is not rediscovered**: `Schedule.cs`'s `ContextMenu` and `MenuItem` are WPF types, not the removed Windows Forms ones. Of the 18 legacy-looking references a name search finds in `Frontend.Client.Windows`, every one is either a WPF type, one of that project's own properties named `StatusBar`/`MainMenu`/`ToolBar` that already returns a `StatusStrip`/`MenuStrip`/`ToolStrip`, or a comment.
- High-DPI: nothing added, per the plan. No `AutoScaleMode`, no `ApplicationHighDpiMode`, no application manifest.
- `Frontend.Client.WPF` acquired no dependency on anything unconverted; it references no other project at all.

## Documentation

`docs/migration-notes.md` gains one row under *Building from source*: both projects are SDK-style `net10.0-windows` and ship in the layout's `bin`, `Frontend.Client` no longer references `DAE.Client.Controls` (with what that means for an extension that got the control library transitively), and the `WPFToolkit.dll` deletion. **No row for `helpaction`**, for the reason above.

`docs/modernization-plan.md`: `ui-frontend-client-port` marked Done with what it found; `ui-windows-client-port` given the form-instantiation pass with the reason; the L5 remark, the WS6 "Current state" paragraph, the layering row, the compile-error table row and the spike-status paragraph all brought up to date; K7 and K8 rewritten.

`AGENTS.md`: both projects and the WPF program added to the "Converted so far" list, and the spike's expected wrapper set reduced from five to three.
