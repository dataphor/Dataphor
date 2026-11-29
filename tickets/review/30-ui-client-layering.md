description: The two client libraries and the command-line script runner now build and run without any Windows user-interface dependency, so a plain console or service application can use them, and the one client feature that needs the server's networking code gets it through a small registration point that a Windows application fills in for itself.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Server/Service/DataphorServiceHostFactory.cs, src/engine/Server/Server.csproj, src/engine/Server.Hosting/DataphorServiceHost.cs, src/client/DAE.Client/DAE.Client.csproj, src/client/DAE.Client/ServerConnection.cs, src/client/DAE.Client/TerminalServices.cs, src/client/DAE.Client/ClientException.cs, src/client/DAE.Client/ClientException.resx, src/client/DAE.Client/EditorDocumentTypeAttribute.cs, src/client/DAE.Client/DAEDataSet.cs, src/client/DAE.Client.Provider/DAE.Client.Provider.csproj, src/windows/DAE.Client.Controls/Design/ColumnNameEditor.cs, src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj, src/hosts/D4Runner/D4Runner.csproj, src/hosts/D4Runner/CommandLineArguments.cs, tests/DAE.Server.Tests/ServerConnectionHostSeamTest.cs, tests/DAE.Server.Tests/TerminalServiceUtilityTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, tools/net-spike/README.md, docs/migration-notes.md, docs/modernization-plan.md, docs/architecture/assemblies.md, docs/reference/compiler-defines.md, docs/reference/data-access-components.md, AGENTS.md
difficulty: medium
----
# Review: separate the client libraries from Windows Forms

First work item of WS6. `src/client/DAE.Client` (the data-access client), `src/client/DAE.Client.Provider` (the ADO.NET provider over it) and `src/hosts/D4Runner` (the script runner) are now SDK-style `net10.0` projects in `Dataphor.slnx`. Nothing a client *does* changed; what changed is the dependency surface and one new registration point.

## What landed

**The seam.** `src/engine/Server/Service/DataphorServiceHostFactory.cs` (new, in the **server** assembly, namespace `Alphora.Dataphor.DAE.Service`) declares `IDataphorServiceHost` — `InstanceName`, `Server`, `Start()`, `Stop()` — and the static `DataphorServiceHostFactory.BuildCall`, a `Func<IDataphorServiceHost>`. `DataphorServiceHost` in the hosting assembly implements the interface by declaration alone; it already had all four members with these signatures. `ServerConnection` holds its field as `IDataphorServiceHost` and builds it through the factory, so `DAE.Client`'s project reference to `src/engine/Server.Hosting` is gone. With no call installed it raises the new `ClientException` code **121137**, whose message names both remedies (install a builder, or mark the alias embedded).

**Nothing installs `BuildCall` yet**, because neither Windows application is converted. Between this item and the two that follow, a *non-embedded* in-process alias raises 121137 — and that is the **default** shape (`InProcessAlias.IsEmbedded` is a plain `bool`, and `src/windows/Dataphoria/Dataphoria.cs:320` creates exactly such an alias on a machine with no alias configuration). Nothing runs either application today, so nothing observes it. `ui-windows-client-port` installs the one line in the Windows client's start-up and `ui-dataphoria-port` in Dataphoria's; both tickets already carry it as a task, with the direct `CoreWCF.NetTcp` package reference and the ASP.NET Core framework reference that clears `NU1902`.

**The `Design/` folder of `DAE.Client` is gone**, split three ways:

- `EditorDocumentTypeAttribute` stayed in the assembly, in `EditorDocumentTypeAttribute.cs`. It is not design-time-only: Dataphoria reads it at run time (`src/windows/Dataphoria/Services/PropertyTextEditor.cs`) and 35 sites across four projects carry it.
- `ColumnNameEditor` moved to `src/windows/DAE.Client.Controls/Design/ColumnNameEditor.cs`, keeping namespace `Alphora.Dataphor.DAE.Client.Design` so only its assembly changed. Measured: 11 `typeof` references (10 in `DAE.Client.Controls`, 1 in `Frontend.Client.Windows`) plus `GridColumnNameEditor`, which derives from it. No reference anywhere is by string.
- `SessionEditor`, `PropertyLastSerializer`, `ActiveLastSerializer`, the uncompiled second `ActiveLastSerializer` in `Design/SessionSerializer.cs`, and the provider's `DAEParameterCollectionEditor` were deleted with the `Editor` and `DesignerSerializer` attributes naming them by `typeof`. The *string* forms of those attributes, and `DesignerSerializationVisibility`, are left exactly as written — they compile with no package reference.

**`TerminalServices.cs`** no longer touches Windows Forms: `InTerminalSession` reads `GetSystemMetrics(SM_REMOTESESSION)` through `user32`, guarded by `OperatingSystem.IsWindows()`, which is how `SystemInformation.TerminalServerSession` is itself implemented. Off Windows it is false, and `ClientName` then falls back to `Environment.MachineName` exactly as it did for a local session.

**Toolbox bitmaps.** The three `[ToolboxBitmap]` attributes in `DAE.Client` and three in the provider went with their `.bmp` resources, so both assemblies' manifests changed. Verified by loading the built assemblies: `DAE.Client` now holds exactly `Alphora.Dataphor.DAE.Client.ClientException.resources` and `…Strings.resources`, the provider exactly `…Provider.ProviderException.resources` — the legacy names, unchanged.

**Dead code deleted.** `View-263.cs` (5,560 lines, an uncompiled pre-rename copy of `View.cs`); the `#if USEASYNCSTOPPROCESS` branch in `DAEDataSet.cs` and the `StopProcessHandler` delegate it was the only user of (the fourth and last site of known defect K5); `Design/SessionSerializer.cs`; and the four unreferenced `.bmp` files left in the provider's `Icons/`.

**Registration.** All three projects are in `Dataphor.slnx` (a new `/client/` folder, and `D4Runner` under `/hosts/`), in the `Bin` list of `tools/layout/Layout.csproj`, and on the `reported` list of `tools/coverage-report/areas.json`. The two `app.config` files are dropped and the three `Properties/AssemblyInfo.cs` files trimmed to `AssemblyTitle` and `AssemblyDescription` (none carried a `DAERegister` attribute).

## How to validate

Build, restore and the layout:

```
dotnet build Dataphor.slnx
dotnet build Dataphor.slnx -c Release
dotnet restore Dataphor.slnx
ls artifacts/layout/debug/bin | grep -iE "D4Runner|DAE.Client"
```

Measured 2026-11-28: **0 errors in both configurations**, and **restore reports no warning at all** — no `NU1902`, which is the reason the seam exists. The layout's `bin/` gains `Alphora.Dataphor.DAE.Client.dll`, `Alphora.Dataphor.DAE.Client.Provider.dll` and `D4Runner.exe` with its `.deps.json` and `.runtimeconfig.json`, in both configurations.

The two new cases, and the ring of existing fixtures around what the diff touches:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ServerConnectionHostSeamTest|FullyQualifiedName~TerminalServiceUtilityTest|FullyQualifiedName~ServiceUtilityTest|FullyQualifiedName~HostBindingHookTest|FullyQualifiedName~CoreWcfProtocolTest|FullyQualifiedName~InstanceManagerTest|FullyQualifiedName~OutOfProcessProtocolTest|FullyQualifiedName~HostProgramTest"
```

**39 of 39 passed, about one minute** (Debug; the two new cases also pass in Release). That filter is the one named in this handoff: the new fixtures plus every fixture that drives `DataphorServiceHost`, the instance list or the runtime layout, which is what the seam and the layout change could break. `HostProgramTest.TheRuntimeLayoutProvidesEveryAssemblyTheHostsDependencyFilesName` is the case that would notice a layout mistake.

The UI projects that are not in the solution yet were compiled through the spike, because the moved editor is named from both of them:

```
python tools/net-spike/run.py <work-dir outside the repo> --only DAE.Client.Controls,Frontend.Client.Windows,Frontend.Client
```

**0 distinct errors in all three** (2026-11-28). The spike now reports `DAE.Client`, `DAE.Client.Provider` and `D4Runner` as "SDK-style, used in place" and builds them from their real project files.

Resource lookup was proved by running it, not by reading the manifest names: a throwaway `net10.0` console program referencing the built provider raised `ClientException` 121137, `ClientException` 121129 (a parameterized message), and `ProviderException` 123100, and each came back as its resource text, not a placeholder. The first of the three is now pinned by a test case; the other two were a one-off check and the program is not kept.

## Tests added

| Test | What it verifies |
|---|---|
| `ServerConnectionHostSeamTest.TheNonEmbeddedAliasBranchBuildsTheInstalledHostAndSaysSoWhenItCannot` | The whole of the branch this item adds, through a stub `IDataphorServiceHost`: that the installed `BuildCall` is what builds the host, that the alias's instance name reaches it, that `autoStart` calls `Start` exactly once, that `ServerConnection.Server` is the host's server, that disposing the connection stops the host (and that nothing stopped it earlier) — then, with the call cleared, that the connection raises `ClientException` 121137 and that its message names `DataphorServiceHostFactory.BuildCall` and `Alphora.Dataphor.DAE.Server.Hosting`. The message assertions double as the resource-lookup check for the converted assembly. |
| `TerminalServiceUtilityTest.TheClientNameIsTheMachineNameOutsideARemoteSession` | The re-implemented session test and the name it produces: that `InTerminalSession` agrees with the window station Windows put the process in (the `SESSIONNAME` environment variable, `Console` locally and `RDP-Tcp#<n>` in a remote session — an oracle independent of the metric, so the case is not circular), and that `ClientName` is `Environment.MachineName` outside a remote session and non-empty inside one. |

Nothing else was added: the project conversions are what the build checks, the attribute deletions are what the compiler checks, and the deleted files were compiled by nothing. `tests/DAE.Server.Tests` now references `src/client/DAE.Client` directly — the first return on this layering, and what makes both cases possible at all.

## Where this deviates from the implement ticket

Five places, each deliberate:

- **The seam file is in `src/engine/Server/Service/`, not `src/engine/Server/Server/`.** Every other file in namespace `Alphora.Dataphor.DAE.Service` inside that project is in `Service/`, and `tools/coverage-report/areas.json` maps that folder to the "WCF services and contracts" area. Assembly and namespace are what the seam needs, and both are as specified.
- **`docs/reference/compiler-defines.md` keeps its `DATAVIEWBOOKMARKS` and `USEASYNCSTOPPROCESS` rows** with their state changed to **not in the tree**, rather than deleting them. That state is one of the four the page documents, and `SKIPBETACHECK` is the existing precedent; deleting a row loses the record of a switch the product once had, and would also make the page's own "55 names" count wrong. The `RELYONCURSORFLAGSAFTERUPDATE` row and the page's lead-in paragraph were corrected too, both having named `View-263.cs`.
- **The provider's `Icons/` folder held four `.bmp` files, not three.** `DAEParameter.bmp` was named by no attribute and compiled by no project; it is deleted with the other three rather than left as a lone dead file in a folder this item empties. It was never in the assembly, so it owes no migration note.
- **`src/client/DAE.Client.Provider/Command.cs` keeps `using System.ComponentModel.Design.Serialization;`.** `GetInstanceDescriptor` returns `InstanceDescriptor`, which lives in that namespace and is in the framework (`System.ComponentModel.TypeConverter`), not in the design-time assembly. The implement ticket expected the using to go; removing it was a compile error. A comment at the site says so.
- **Two inherited compile errors in `src/hosts/D4Runner/CommandLineArguments.cs` were fixed in place** (a bug met along the way; the project would not build otherwise). This item is the first thing ever to compile that file, and C# 14 made `field` a keyword inside a property accessor: a `foreach` variable is renamed `enumField`, and one field read is qualified `this.field`, matching how the accessors around it already spell theirs. That is the live half of known defect K23, which is now marked **fixed** in the plan; replacing the vendored parser outright is still WS10's `tool-cli-skeleton`.

## Known gaps — read these first

- **The seam is inert.** Nothing in the product installs `BuildCall`, so a non-embedded in-process alias raises 121137 until `ui-windows-client-port` and `ui-dataphoria-port` land. The stub-based test is the only thing exercising the branch; **no real `DataphorServiceHost` has been built through the factory.** It implements the interface by declaration and all four members pre-date this change, so the risk is low, but it is untested end to end and worth a look.
- **`DAE.Client` still references the server assembly**, for the *embedded* in-process alias (`new Server.Server()`, `InstanceManager`, `ServerConfiguration`). That assembly carries `CoreWCF.Primitives` and `<FrameworkReference Include="Microsoft.AspNetCore.App" />`, so **every user of `DAE.Client` — the provider and the script runner included — still needs the ASP.NET Core shared runtime at run time**, which every .NET SDK and ASP.NET Core runtime install provides. Shedding it would mean a second seam for the embedded alias and is out of scope. Tripwires record it at the code site (`ServerConnection.cs`, in the comment above the embedded branch) and in `DAE.Client.csproj`, with the revisit condition: a client deployment that cannot carry that runtime. **WS9's ClickOnce item needs to know this**, and the plan now says so.
- **`D4Runner` was run once, by hand, and nothing in the suite runs it.** `artifacts/layout/debug/bin/D4Runner.exe` with no arguments prints its missing-script message and the full usage, which is the path through the vendored parser that the `field`-keyword fix touched - the enum listing (`/Options:{None|ShowPrepareTime|...}`) is the renamed `foreach` block, so that fix is proved at run time and not only by the compiler. **What has not been run is the program against a server**: executing an actual script goes through `DataSession`, a connection alias and `ScriptExecutionUtility`, and no automated pass covers it. `debt-test-shipped-host-executable` is the precedent for that kind of gap on the host executables; this one has no ticket.
- **`src/client/DAE.Client.Provider/Exception.cs` is left in place.** It declares `DAEProviderException`, which nothing references and no project compiles, before or after this change. It is a stray with a named owner (`build-globbing-cleanup`), so it was not deleted here — but it is exactly the kind of file that would be swept into the assembly if that ticket switches this project to default globbing without deleting it first.
- **`tools/net-spike/EngineCheck` was not extended** to cover the two client assemblies' resource names. It has a fixed list of 17 assemblies and is a throwaway harness scheduled for deletion (`hygiene-remove-net-spike`); the resource names were verified by hand instead (above) and the live one is pinned by a test.
- **Four `DefineConstants` sets are now empty in Release.** `DAE.Client` and the provider had only `SIGNASSEMBLIES` in the legacy Release set, so the set minus that constant is nothing; both project files set `<DefineConstants></DefineConstants>` outright, which is what keeps the SDK's default `TRACE` out. Measured: Debug `DEBUG;TRACE;DEBUG`, Release `;RELEASE` for both, and `TRACE;RELEASE` for `D4Runner`, whose legacy Release set had `TRACE`.
- **`DataReader.cs` in the provider reports six `CS8073` warnings** ("the result of the expression is always true since a value of type `Tag` is never equal to `null`") and `Command.cs` two `CS0114`. They are inherited code that nothing had compiled on a modern compiler before, they are visible rather than suppressed, and they are not this item's to fix — but the `CS8073` set is a real smell worth a reader's judgement about whether it hides a defect in how a `Tag` absence is detected.

- **One downstream plan ticket carries a count this item measured differently.** `tickets/plan/31-ui-controls-port.md` says eleven properties in `DAE.Client.Controls` name `ColumnNameEditor` with `typeof`; the measured number is ten in that project plus one in `Frontend.Client.Windows` (and `GridColumnNameEditor`, which derives from it). Nothing turns on the number - the move has landed and all three compile - and the ticket was left alone rather than edited from another stage.

## Documentation updated in the same commit

- `docs/migration-notes.md` — five entries: the registration call a non-embedded in-process alias now needs (with the one line to add); `ColumnNameEditor`'s move to the controls assembly; the removed design-time types and the six toolbox bitmaps; the removed `StopProcessHandler`; and, under *Building from source*, the three projects' new target framework.
- `docs/modernization-plan.md` — the WS6 `ui-client-layering` row marked **Done** with what landed and the ASP.NET-Core correction; the WS6 layering issue row and current-state paragraph; the WS5 *What this hands on* bullet for this item marked settled; K5's client site recorded as deleted; K23 marked **fixed**; the Appendix A state-table row for `D4Runner`.
- `docs/architecture/assemblies.md` — the seam named on the server row, the client row says it is plain `net10.0` with no user-interface dependency, and a row added for the provider. Page sizes still pass (`python tools/docs-size-check/check_size.py`: 13 files, 0 over the limit).
- `docs/reference/compiler-defines.md`, `docs/reference/data-access-components.md` — the three rows and one sentence that named `View-263.cs` or the two dead switches.
- `AGENTS.md` — the "Converted so far" list, the spike's expected results, and the "a file on disk is not necessarily compiled" bullet, whose two examples were both stale (`View-263.cs` is gone and `libraries/Connection/Source`'s duplicates were deleted by `device-connection-cleanup`); it now carries a measured count, 26 uncompiled `.cs` files, mostly `src/windows/Dataphoria/SchemaDesigner/`.
- `tools/net-spike/README.md` — the converted-project list and three result rows.

Documentation link check passes: `python tools/docs-link-check/check_links.py docs` — 508 files, 3,783 links, 0 errors.
