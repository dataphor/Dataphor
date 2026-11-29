description: Build the client-neutral user-interface layer — the classes that a form document describes — and the WPF scheduling controls on the new .NET, drop a fifteen-year-old third-party control binary from the scheduler test program, and fix a one-character typo in a shipped file that stops one kind of form element from ever being recognised.
prereq: ui-controls-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Frontend.Client.csproj, src/client/Frontend.Client/Pipe.cs, src/client/Frontend.Client/ScriptAction.cs, src/windows/Frontend.Client.WPF/Frontend.Client.WPF.csproj, tests/Frontend.Client.WPF.Tests/, tests/Frontend.Client.WPF.Tests/WPFToolkit.dll, libraries/Frontend/Documents/Windows.NodeTypes.dnt, tests/UI.Tests/, Dataphor.slnx, tools/layout/Layout.csproj, docs/migration-notes.md, docs/modernization-plan.md
difficulty: medium
----
# Port the client-neutral user-interface layer and the WPF controls

Third work item of WS6. `src/client/Frontend.Client` (assembly `Alphora.Dataphor.Frontend.Client`, 33 files, 13,094 lines) holds the client-*neutral* half of the user-interface layer: the node classes and interfaces a form document names, the actions, the document pipe, the serializer that turns a form document into a node tree, and the node-type registration model. `src/windows/Frontend.Client.WPF` (20 files, 2,332 lines) holds the WPF scheduling controls the Windows client hosts inside a Windows Forms form. Both compile against `net10.0-windows` today with no errors and neither has been run.

## Scope

- Convert `Frontend.Client.csproj` to SDK-style `net10.0-windows` with explicit item lists, into `Dataphor.slnx` and the `Bin` list of `tools/layout/Layout.csproj`. It needs `System.Drawing` for real — `Action.Image.cs` and `ImageUtility.cs` load and draw images — which is why it is a Windows target and not `net10.0`; `UseWindowsForms` is the simplest way to get the Windows Desktop framework's `System.Drawing` and is what the consuming projects use anyway. It uses no Windows Forms type itself (checked: no `using System.Windows.Forms` anywhere in the project). Drop the legacy `System.Web` reference — nothing in the project uses it.
- Convert `Frontend.Client.WPF.csproj` to SDK-style `net10.0-windows` with `UseWPF`, into the solution and the layout.
- Convert `tests/Frontend.Client.WPF.Tests` and retire its third-party binary (below).
- Break the last compile-time dependency on the Windows control library (below).
- Fix known defect K7 in this project, and the node-type registration typo.
- Extend the Windows user-interface test project `ui-controls-port` creates with the node-type registration test (below).

## Breaking the dependency on the control library

`Frontend.Client` references `src/windows/DAE.Client.Controls` for exactly three attributes, all in `ScriptAction.cs` (lines 86, 134 and 494): `[Editor(typeof(Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditor), typeof(System.Drawing.Design.UITypeEditor))]`. Twenty-odd other properties in the same project — in `Action.cs`, `Data.cs`, `DataAction.cs` and `FormAction.cs` — declare the *same* editor by string: `[Editor("Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditor,Alphora.Dataphor.DAE.Client.Controls", "System.Drawing.Design.UITypeEditor,System.Drawing")]`. The two forms resolve identically through `TypeDescriptor` at run time, which is how the IDE's property grid reaches the editor. Change the three to the string form, exactly as written in the neighbouring files, and remove the project reference: the client-neutral layer then has no compile-time dependency on a Windows control library, which is what the plan's layering row is about. The only other mention of that assembly here is three comments in `ElementInterfaces.cs` noting that three enumerations are duplicated from it; leave them.

## The node-type registration typo

`libraries/Frontend/Documents/Windows.NodeTypes.dnt` is the shipped node-type table: the document a client reads to learn which element name maps to which class in which assembly, 69 entries over two namespaces. Line 17 reads `<notetype name="helpaction"/>` — `notetype`, not `nodetype`. So `helpaction` has never been registered, although `HelpAction` exists (`src/client/Frontend.Client/Action.cs:452`) and `samples/Sample.Components/Documents/Sample02.dfd` uses it. `repro: static` — found by reading the file and the sample, not by running a client, because no client runs yet; the registration test below is what confirms it.

Fix the typo. Adding a node type is additive: a form naming `helpaction` goes from unusable to working, and nothing that worked stops working. It does change what an application can observe, so `docs/migration-notes.md` gets an entry. Do not "fix" anything else in that document: the names in it are a compatibility surface, and the test below is the guard against the next typo.

## K7, and what it is really about

`src/client/Frontend.Client/Pipe.cs:482` catches `ThreadAbortException` and calls `Thread.ResetAbort()`, which throws `PlatformNotSupportedException` on modern .NET. The important measurement: **nothing in the tree calls `Thread.Abort()`** — searched across `Frontend.Client`, `Frontend.Client.Windows`, `Dataphoria` and `DAE.Client` on 2026-11-28, the only hits are the three `ResetAbort` sites themselves. `Thread.Abort` is itself unsupported on .NET 10, so the exception the handler catches can no longer be raised by anything. Delete the handler (its comment explains it was only there to stop an abort from killing the pipe's worker thread) rather than replacing it with cooperative cancellation, which there is no caller for. The other two sites are in `Dataphoria/Program.cs` and `ConfigurationUtility/Program.cs` and belong to those items.

## The WPF test program

`tests/Frontend.Client.WPF.Tests` is a hand-driven WPF application (415 lines, `App.xaml` plus two windows) that hosts the scheduler controls with the styles a real application would give them: it is the only thing in the tree that exercises `ScheduleWeek`, `ScheduleDay` and their appointment and shift templates. The plan leaves its future to WS6. Keep it — it is cheap and it is the only harness for those controls — and make it honest:

- Convert it to SDK-style `net10.0-windows` with `UseWPF`, and put it in `Dataphor.slnx` so that CI compiles it. It declares no test framework, so `dotnet test` ignores it; it is a program a person runs, and the project should say so in a comment.
- Delete the reference to `WPFToolkit, Version=3.5.40128.1` and the checked-in `tests/Frontend.Client.WPF.Tests/WPFToolkit.dll`. The toolkit is used for exactly one element, `<Custom:DatePicker>` in `Window1.xaml:120`; `DatePicker` has been in `System.Windows.Controls` since .NET Framework 4.0, so dropping the `Custom` XML namespace and writing `<DatePicker …>` is the whole change.

## Tests

In the Windows user-interface test project `ui-controls-port` creates (`tests/UI.Tests` or whatever that item settled on):

- **The shipped node-type table agrees with the assemblies.** Read `libraries/Frontend/Documents/Windows.NodeTypes.dnt`, and for every `<namespace>` whose assembly is one this project can load, assert that each `<nodetype name="…"/>` resolves to a public, instantiable class in that namespace and assembly, and — the other direction, which is what caught the typo — that every element name the table *should* carry is carried: no element in the document is spelled with a tag other than `nodetype`. Covering the `Alphora.Dataphor.Frontend.Client` namespace (26 of the 69 entries) is this item's half; `ui-windows-client-port` extends the same case to the `Alphora.Dataphor.Frontend.Client.Windows` namespace, which is the other 43 and where the `helpaction` entry lives. Pin the counts so that a lost entry fails rather than passing quietly.
- Nothing for the two project conversions, the deleted `System.Web` reference or the attribute-form change: the build and the compiler check those.

**The plan assigns "deserialize every repository form in a test" to this work item; it is moved to `ui-windows-client-port`, and here is why.** A form document's root element is `interface`, which `Windows.NodeTypes.dnt` maps to `forminterface` in `Alphora.Dataphor.Frontend.Client.Windows` — 43 of the 69 node types, every visual element among them, live in the Windows client assembly, which this item does not convert. Instantiating a node tree from a repository form is therefore not possible until that assembly builds. What *is* possible here is the registration test above, which is the part of that intent that does not need the Windows client, and it is where the typo surfaces. `ui-windows-client-port` carries the instantiation pass over the whole corpus. Say this in the handoff so the plan's table can be corrected when that item lands.

## Edge cases & interactions

- **`ScriptAction` still compiles C# and Visual Basic at run time through `System.CodeDom`**, and that is the *next* item's work (`ui-scriptaction-roslyn`). Measured 2026-11-28: on `net10.0-windows` with `UseWindowsForms`, `Microsoft.CSharp.CSharpCodeProvider`, `Microsoft.VisualBasic.VBCodeProvider` and `System.CodeDom.Compiler.CompilerParameters` all compile with **no package reference and no warning** (the Windows Desktop framework carries `System.CodeDom`), and `CompileAssemblyFromSource` then throws `System.PlatformNotSupportedException: Operation is not supported on this platform.` at run time. So this item needs no package for it and must not try to fix it; known defect K8 is now *verified* rather than static, and the handoff should say so.
- **Resource base names.** `Strings` here is generated (`Strings.Designer.cs` from `Strings.resx`) and `ClientException` looks its resources up by hard-coded base name, as every assembly in this tree does. Verify one of each after the conversion.
- **`Strings.Designer.cs` is generated code with `DependentUpon` metadata**; `Directory.Build.props` turns the SDK's resource-naming convention off (`EmbeddedResourceUseDependentUponConvention=false`) precisely so that these keep their legacy manifest names. Keep the `DependentUpon` on the `EmbeddedResource` item.
- **`Frontend.Client.WPF` is referenced by `Frontend.Client.Windows`** (`Schedule.cs` hosts the WPF controls in a Windows Forms `ElementHost`), which is not converted yet. The WPF project must not acquire a dependency on anything that is.
- **`Schedule.cs`'s `ContextMenu` and `MenuItem` are WPF types, not the removed Windows Forms ones.** That file is in `Frontend.Client.Windows`, not here, but the next item will meet it: of the 18 legacy-looking references a name search finds in that project, every one is either a WPF type, one of its own properties named `StatusBar`/`MainMenu`/`ToolBar` that already returns a `StatusStrip`/`MenuStrip`/`ToolStrip`, or a comment. Record that for `ui-windows-client-port` rather than letting it be rediscovered.
- **The node-type table is read from the shipped library folder**, so the layout must carry the fixed document; `tools/layout/Layout.csproj` already assembles `libraries/Frontend`, so the fix reaches the layout with no project change — confirm it does.
- **High-DPI stays unaware**, per the plan.
- **`app.config`** goes from both projects, as it did from the client and the hosts.

## TODO

- Convert `Frontend.Client.csproj` and `Frontend.Client.WPF.csproj` to SDK-style `net10.0-windows` with explicit item lists; add both to `Dataphor.slnx` and the layout's `Bin` list; drop `System.Web` and the `app.config` files.
- Change the three `typeof`-form `[Editor]` attributes in `ScriptAction.cs` to the string form used by the neighbouring files, and remove the `DAE.Client.Controls` project reference.
- Delete the `catch (ThreadAbortException)` block in `Pipe.cs` (K7 here).
- Fix `notetype` to `nodetype` in `libraries/Frontend/Documents/Windows.NodeTypes.dnt`.
- Convert `tests/Frontend.Client.WPF.Tests` to SDK-style `net10.0-windows` WPF, replace `Custom:DatePicker` with the in-box `DatePicker`, drop the `WPFToolkit` reference and delete `tests/Frontend.Client.WPF.Tests/WPFToolkit.dll`; add the project to `Dataphor.slnx` with a comment saying it is a program a person runs, not an automated test.
- Add the node-type registration test to the Windows user-interface test project; confirm it fails before the typo fix and passes after.
- `dotnet build Dataphor.slnx` clean in Debug and Release; `dotnet restore Dataphor.slnx` with no audit warning. Run the new test plus `FormDocumentCorpusTest`, `FormCustomizationTest`, `FrontendClientTypesTest`, `FrontendDerivationGoldenTest` and the control-construction fixture from `ui-controls-port`; name the filters in the handoff.
- Start the WPF test program once by hand and say in the handoff what it showed (it is the only check the scheduler controls have).
- `docs/migration-notes.md`: `helpaction` is now a registered node type; the two projects' new target framework; the deleted `WPFToolkit` binary.
- Mark `ui-frontend-client-port` **Done** in the plan's WS6 work-item table, note that the form-instantiation test moved to `ui-windows-client-port` and why, and update the K7 and K8 rows of the known-defect table (K7's first site fixed; K8 now verified, with the exception text).
