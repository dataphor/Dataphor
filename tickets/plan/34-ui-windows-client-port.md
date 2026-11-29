description: Build the Windows desktop client and its program on the new .NET and get it to start, then prove that every form in the repository can still be turned into a live screen.
prereq: ui-frontend-client-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/, src/windows/Frontend.Client.Windows/Frontend.Client.Windows.csproj, src/windows/Frontend.Client.Windows/Session.cs, src/windows/Frontend.Client.Windows/FormAction.cs, src/windows/Frontend.Client.Windows/StaticElement.cs, src/windows/Frontend.Client.Windows/Forms/ImageCaptureForm.cs, src/windows/Frontend.Client.Windows/TextEditor/, src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj, src/windows/WindowsClient/Start.cs, tests/UI.Tests/, Dataphor.slnx, tools/layout/Layout.csproj, docs/migration-notes.md, docs/modernization-plan.md
difficulty: hard
----
# Port the Windows client and make it start

Fifth work item of WS6. `src/windows/Frontend.Client.Windows` (assembly `Alphora.Dataphor.Frontend.Client.Windows`, 55 files, 21,191 lines, 15 resource files) is the Windows implementation of the user-interface layer: the form, dialog and menu infrastructure, every visual element a form document can name, the client session, the error list, the image capture form and the text editors. `src/windows/WindowsClient` is the program that starts it (`Start.cs`, 195 lines across three files, assembly and executable name from the legacy project file). Both compile against `net10.0-windows` today with no errors, and neither has been run.

**Done when** the client builds from `Dataphor.slnx`, starts, shows its connection form, and the form corpus test below passes. Running an application end to end against a live server is the next item (`ui-windows-client-runs`); this one is "it builds, it starts, and every form in the repository turns into a node tree".

## What the legacy-control work is here: nothing

The plan's issue table names this project as one of four holding the ~270 references to the removed menu, toolbar and status-bar types, and known defect K24 names it too. Measured per symbol on 2026-11-28, that is **wrong for this project**: a name search finds 18 references and not one of them is a removed type.

- `Forms/BaseForm.cs` already builds the form's menu and toolbar out of `MenuStrip`, `ToolStrip`, `ToolStripMenuItem` and `StatusStrip`, behind this project's own `IWindowsBarItem` abstraction (`WindowsInterfaces.cs`, `Menu.cs`). Its properties are *named* `MainMenu`, `ToolBar` and `StatusBar` and return `MenuStrip`, `ToolStrip` and `StatusStrip` — which is what a name search counted.
- `Schedule.cs`'s `ContextMenu` and `MenuItem` are the **WPF** types (`System.Windows.Controls`); the file hosts the WPF scheduling controls in a Windows Forms `ElementHost` and builds a WPF context menu for them.
- The rest are comments.

So the port here is the project file, the resources, and the APIs that compile and throw. The planner should correct the plan's issue-table row and the K24 row with the measured per-project split rather than leave the number to be rediscovered. A name search for the seven type names finds 267 references across the tree: `Dataphoria` 182 (all real), `DAE.Client.Controls` 52 (43 real — its own `ToolBar` and `ToolBarButton` account for the other 9), `DAE.Service.ConfigurationUtility` 15 (all real), and this project 18 (**none** real). So the work is 240 references in three projects, not ~270 in four.

## What the real work is

**Known defects.** K9 is here: `FormAction.cs:14` calls `System.Diagnostics.Process.Start(URL)`, which needs `UseShellExecute = true` on modern .NET or it throws. It is one of the nine sites the defect counts; the other eight are in Dataphoria and `DAE.Client.Controls`. `Forms/ImageCaptureForm.cs` has two `avicap32.dll` declarations (webcam capture, supported on Windows, port as-is, test by hand once). `StaticElement.cs` hosts an embedded `WebBrowser` control (supported, same treatment).

**Client-side library download.** `Session.cs:527` calls `Assembly.LoadFrom` on an assembly the client downloaded from the server — one of the two sites the plan's "Client-side library download and `Assembly.LoadFrom`" row counts, and the one in a client. WS2 settled the server-side shape in `src/engine/Base.Windows/LibraryAssemblyResolver.cs`; the planner decides whether the client's download path uses that resolver or keeps `LoadFrom` with the modern loader's behaviour, and says which, because an application with custom C# extensions (the first application to move has many) reaches the client through exactly this path.

**The service-host registration.** `ui-client-layering` replaced `DAE.Client`'s project reference to the hosting assembly with a factory call, `DataphorServiceHostFactory.BuildCall`, and **nothing installs it**: until this item does, an in-process alias with "Embedded" unchecked raises `ClientException` 121137 instead of starting a server in the client's process. Install it in the client program's start-up —

```csharp
DataphorServiceHostFactory.BuildCall = () => new DataphorServiceHost();
```

— and give the executable project the direct `CoreWCF.NetTcp` package reference and `<FrameworkReference Include="Microsoft.AspNetCore.App" />` that the package-audit measurement in `protocol-corewcf-host` requires of any project receiving that package, or restore reports `NU1902`, which `AGENTS.md` forbids suppressing. Settle whether the reference and the registration belong in the executable project alone (which is where start-up lives) or in `Frontend.Client.Windows`; the executable is the smaller surface and is what this ticket assumes.

**The text editors.** `TextEditor/TextEdit.cs` and `TextEditor/DBTextEdit.cs` use the checked-in `external/ICSharpCode.TextEditor.dll`, a .NET Framework binary. Measured 2026-11-28 on a scratch `net10.0-windows` project: that binary **loads and works on .NET 10** — `TextEditorControl` constructs, can be added to a shown form and creates its window handle, and `ICSharpCode.TextEditor.Document.HighlightingManager.Manager` initialises. So this item ports against the existing binary and does **not** need the editor replaced first; `ui-editor-and-docking` replaces it afterwards, with both consumers then building and running, which is the only way that swap can be verified. The same measurement found `external/WeifenLuo.WinFormsUI.Docking.dll` working and `external/Ascend.Windows.Forms.dll` broken; neither is used here.

**Resources.** 15 resource files, of which two carry a binary-serialized entry: `ErrorListView.resx` (`imageList.ImageStream`) and `Forms/ServerConnectForm.resx` (`FImageList.ImageStream`). Both are `ImageList` image streams, and the modern reader handles that form: the first of the two was loaded on .NET 10 in the measurement above and came back as a `System.Windows.Forms.ImageListStreamer` holding its images. The plan's resource row ("some with binary-serialized content … *unknown*") is answered: ten such entries exist in the whole tree, all of them image streams, all readable. What is left in these 15 files is strings, icons, bitmaps, colours, points and booleans, all converter-based.

## The form corpus test

**The plan assigns "deserialize every repository form in a test" to `ui-frontend-client-port`; it belongs here**, because 43 of the 69 node types the shipped table registers — every visual element among them — live in this assembly, so nothing can instantiate a form until it builds. That item carries the half that does not need this assembly (the node-type table agrees with the `Alphora.Dataphor.Frontend.Client` namespace) and this item carries the rest.

What makes it cheap: **no server is needed.** `Frontend.Client.Deserializer` is constructed with a `NodeTypeTable` alone (`new Deserializer(table)`) and `Deserialize(documentText, instance)` builds the node tree; the session and the document pipe are needed only to *fetch* a document and to activate the nodes. So the test loads `libraries/Frontend/Documents/Windows.NodeTypes.dnt` into a table, walks every `.dfd` and `.dfdx` under `samples/`, `libraries/` and `tests/libraries/`, and deserializes each one, asserting that the tree is built and that the deserializer reported no errors. For a `.dfdx` — a customization naming ancestor documents plus a delta — settle what the pass does: merging needs the pipe to resolve the ancestors, so either exclude customizations with the reason stated (`FormDocumentCorpusTest` in `tests/DAE.Server.Tests` already distinguishes them and already proves they *parse*) or merge them from the file system.

Three things for the planner to settle:

- **Where the corpus walk comes from.** `tests/DAE.Server.Tests/FormDocumentCorpusTest.cs` already has the discovery rule and a `FormDocument` type, but it is a test assembly and must not be referenced by another. The honest options are a duplicated fifteen-line walk with a comment naming its sibling, or a small shared `net10.0` library under `tests/` holding only the discovery. Prefer the duplicate while there is one consumer.
- **Whether property setters reach the session during deserialization.** Most node properties guard on `Active`, which is false before activation, but if any setter needs a host or a session the pass will say which forms and the planner decides whether to give the test a minimal host or to exclude those properties. Record what it turns out to be — it is the one unknown in the design.
- **The counts to pin**, so that a form that stops being discovered fails rather than passing quietly, the way the existing corpus fixtures do.

Extend the node-type registration case from `ui-frontend-client-port` to this assembly's 43 entries in the same pass.

## Edge cases the implement ticket must carry

- **The executable project carries ClickOnce metadata** (`PublishFile` items naming `ICSharpCode.TextEditor` among others). ClickOnce deployment of this client is in real use (plan, decision Q3) and WS9 owns making it work; this conversion must not make it impossible. Keep the executable a normal SDK Windows Forms application, note in the handoff what ClickOnce state was carried or dropped, and leave the publish profile to `installer-clickonce-client`.
- **High-DPI stays unaware**, per the plan. This is the project where a stray `ApplicationHighDpiMode` or an `app.config`/`runtimeconfig` DPI setting would change the whole client's layout. The legacy `app.config` goes; check what it said first.
- **`Application.OnThreadException` and the error list.** The client's exception display (`Session.HandleException`, `ErrorListView`, `Forms/ExceptionForm.cs`) is the surface every failure in the client is seen through, and the tray configuration utility calls into it too (`ui-config-utility` depends on this assembly for exactly that). Keep it working; a broken error dialog hides every other defect this phase is trying to find.
- **Resource base names** are looked up by hard-coded string in `Strings` and `ClientException`, as in every assembly here.
- **`Frontend.Client.WPF`** is referenced for the scheduler; it is converted by the previous item, and this project is the only consumer.
- **The layout.** Add both projects to the `Bin` list of `tools/layout/Layout.csproj`; `ui-controls-port` settled how a `net10.0-windows` project joins that list, so follow it.
- **Starting the client is part of the verification, not a nice-to-have.** Say in the handoff what was clicked: the connection form listing aliases, an alias edited, the "Embedded" check box both ways, and the error dialog raised once on purpose.
- **Keep the node base classes and interfaces source-compatible** (decision D16) — this is the assembly whose classes application extensions derive from, and every change to one of them goes into `docs/migration-notes.md`.
