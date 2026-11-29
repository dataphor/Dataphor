description: Build the desktop client program itself on the new .NET, make the in-process server option work again, and start the client by hand to confirm it comes up and shows its connection screen.
prereq: ui-windows-client-assembly
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj, src/windows/WindowsClient/Start.cs, src/windows/WindowsClient/Properties/AssemblyInfo.cs, src/windows/WindowsClient/Properties/app.manifest, src/windows/WindowsClient/app.config, src/engine/Server/Service/DataphorServiceHostFactory.cs, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, docs/migration-notes.md, docs/modernization-plan.md
difficulty: medium
----
# Convert the Windows client program and start it

Work item `ui-windows-client-port` of WS6, the second half (the first is `ui-windows-client-assembly`, which converts the library this program draws with). `src/windows/WindowsClient` is the program: `Start.cs` (one class, 195 lines across three files with the assembly information and the application manifest), assembly and executable name `WindowsClient`. It parses `-alias`, `-application` and `-user`, shows the connection form when no alias is given, opens a `DataSession`, picks the application, and hands a `Frontend.Client.Windows.Session` the starting document.

**Done when** `WindowsClient.exe` builds from `Dataphor.slnx` in both configurations, ships in the runtime layout's `bin`, and has been started by hand and seen to show its connection form, with what was clicked written into the handoff. Running an application end to end against a live server is the next item (`ui-windows-client-runs`).

## This has already been done once, in a scratch folder

Measured 2026-11-29 while planning: the sources were copied out, given the SDK project file described below, built against the repository's own converted projects, and **started**. The build reported **0 warnings and 0 errors**, restore reported no `NU1902`, and the process came up with its main window titled *Connect to Server*. So the conversion is known to work; re-measure only if the build disagrees.

## The project file

Follow `src/hosts/DAEServer/DAEServer.csproj` for the executable shape and `src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj` for the Windows half. Specifics:

- `net10.0-windows`, `UseWindowsForms`, `OutputType` `WinExe`, `AssemblyName` `WindowsClient`, `RootNamespace` `Frontend.Client.Windows.Executable`, `StartupObject` `Alphora.Dataphor.Frontend.Client.Windows.Executable.Start`, `ApplicationIcon` `WinClient2.ico`. The assembly and executable name is a compatibility surface: shortcuts, ClickOnce deployments and the installer all name `WindowsClient.exe`. No `UseWPF` — the program itself has no XAML; the library carries that.
- `DefineConstants` set outright: empty, plus `DEBUG;TRACE` in Debug.
- Project references: `Base`, `DAE`, `DAE.Client`, `Frontend.Client`, `Frontend.Client.Windows`, `Server.Hosting`, and **all three catalog stores** (`Store.SQLite`, `Store.MSSQL`, `Store.PGSQL`). The three stores are not compiled against and are not optional, for exactly the reason `DAEServer.csproj`'s comment gives: an in-process alias starts a server that resolves its catalog store from a class name with `Type.GetType`, and on .NET 10 an assembly that sits beside the executable but is not named in its `.deps.json` cannot be loaded by simple name — there is no app-local probing to fall back on, so the server fails to start with error 115107. All three rather than the default alone, so that an existing in-process alias configured against a SQL Server or PostgreSQL catalog store keeps working; measured, the two extra stores cost the Debug output **1,615,289 bytes and 7 files** (65,480,029 → 67,095,318 bytes, 82 → 89 files), which is 2.5 % of a payload Roslyn already contributes 24.87 MiB to. Copy `DAEServer.csproj`'s comment, adapted.
- `CoreWCF.NetTcp` as a direct `PackageReference` plus `<FrameworkReference Include="Microsoft.AspNetCore.App" />`. This project gets `CoreWCF.NetTcp` through the `Server.Hosting` reference, and a project that gets it only that way reports `NU1902` for its `Microsoft.AspNetCore.*` 2.3.10 dependencies, which `AGENTS.md` forbids suppressing; declaring the package directly lets NuGet's package-override mechanism substitute the in-box ASP.NET Core 10 assemblies. `Server.Hosting.csproj` records the measurement and `DAEServer.csproj`, `DAE.Server.Tests.csproj` and `UI.Tests.csproj` all carry the same two lines with the same comment. The consequence to state in the comment: the client needs the ASP.NET Core shared runtime as well as the .NET one.
- `Properties/AssemblyInfo.cs` keeps only `AssemblyTitle` and `AssemblyDescription`, as every converted project's does.
- Compile items: `Properties\AssemblyInfo.cs` and `Start.cs`. The two icons and `DataphorFrontendLogo.gif` are not compiled or embedded by the legacy project and stay as they are; only `WinClient2.ico` is used, as `ApplicationIcon`.

## The service-host registration

`ui-client-layering` replaced `DAE.Client`'s project reference to the hosting assembly with a seam in the server assembly — the interface `IDataphorServiceHost` and the static `DataphorServiceHostFactory.BuildCall` — and **nothing installs it**. Until this ticket does, an in-process alias with "Embedded" unchecked raises `ClientException` 121137 (`ServiceHostFactoryNotInstalled`) instead of starting a full server with network endpoints inside the client's process, which is a real feature. One line in `Start.Main`, before anything can open a connection:

```csharp
DataphorServiceHostFactory.BuildCall = () => new DataphorServiceHost();
```

Put it in the executable, not in `Frontend.Client.Windows`. Two reasons: start-up is where a process-wide static belongs, and the library has two other consumers — `Dataphoria`, which installs its own line in `ui-dataphoria-port`, and `DAE.Service.ConfigurationUtility`, which uses no Dataphor client at all and must not acquire a hosting dependency. Add the `using` for `Alphora.Dataphor.DAE.Service` or spell both names, whichever reads better beside the file's existing `using` block. The class comment on `DataphorServiceHostFactory` already documents the one-line form; nothing in that file needs changing.

## The dead configuration files

- **`app.config` goes.** It asks for three things: `gcConcurrent enabled="true"`, which is the .NET default (unlike `DAEServer`, which writes `ServerGarbageCollection` and `ConcurrentGarbageCollection` into its project file because the *service's* config asked for non-default values); a `<system.runtime.remoting><customErrors>` element, remoting being gone; and `<supportedRuntime>`, which is a .NET Framework concept. So nothing moves into the project file and nothing goes into `runtimeconfig.json`. Delete the file and say in the handoff what it said, so the next reader does not have to go to git history.
- **`Properties/app.manifest` goes too, with its `ApplicationManifest` property.** It declares `requestedExecutionLevel level="asInvoker" uiAccess="false"`, which is exactly what the SDK's own default Win32 manifest declares for a `WinExe`, and an `applicationRequestMinimum`/`PermissionSet` block, which is code-access security the runtime does not honour. The ClickOnce properties around it go the same way: `TargetZone LocalIntranet`, `UseApplicationTrust`, `GenerateManifests`, `SignManifests`, `ManifestCertificateThumbprint` and `ManifestKeyFile` are partial-trust and ClickOnce-era settings with no .NET equivalent, and `installer-clickonce-client` (WS9) builds the publish profile that replaces them.
- **High-DPI stays unaware, and doing nothing is what achieves it.** Measured 2026-11-29: a `net10.0-windows` Windows Forms program with no `ApplicationHighDpiMode`, no manifest and no `ApplicationConfiguration.Initialize()` call reports `Application.HighDpiMode` `DpiUnaware`, process DPI awareness 0 and a `DeviceDpi` of 96, and its generated `runtimeconfig.json` carries no DPI property at all. The `SystemAware` default people remember belongs to the .NET 6+ project template's generated `Initialize()` call, which this program does not have and must not get. So: add no `ApplicationHighDpiMode`, add no `dpiAware` manifest element, do not call `ApplicationConfiguration.Initialize()` or `Application.SetHighDpiMode`, and do not set `AutoScaleMode` anywhere. `feat-windows-client-dpi-awareness` in `backlog/` owns changing it later, and the knob it will turn is `<ApplicationHighDpiMode>` with that call, not a manifest.

## ClickOnce

ClickOnce deployment of this client is in real use (plan decision Q3) and WS9's `installer-clickonce-client` owns making it work again. This conversion must not make it impossible, which means: keep the project an ordinary SDK Windows Forms application (`dotnet publish` with a ClickOnce profile is how .NET 10 publishes one), and **drop the legacy `PublishFile` list** — fourteen entries naming assemblies by simple name, `ICSharpCode.TextEditor` among them, which the SDK's publish does not read and which name an assembly `ui-editor-and-docking` is about to replace. Say in the handoff that the list was dropped and that nothing in it survives into a `.pubxml`, so WS9 starts from the project's real reference closure rather than from a 2015 inventory. `ui-editor-and-docking` lists this project file in its own `files:` for the text-editor entry; there will be nothing there for it to change, which is the right answer.

## Verification

This program has no automated test and gets none here. `test-ui-smoke` (already filed, prereq `ui-windows-client-runs`) is the ticket that drives it with UI Automation — "Windows client starts, opens a derived browse and an edit form, saves a row" — and `AGENTS.md` records that `tests/UI.Tests` has no case that starts an executable. So the verification is the build, CI, and a by-hand pass. **Write down what was clicked**, as the plan's manual-checklist habit asks:

- `WindowsClient.exe` with no arguments: the connection form appears and lists the aliases in the machine and user alias lists.
- An alias edited and saved, and the **"Embedded" check box tried both ways** — that is the one path the `BuildCall` line above exists for, and with it missing the unchecked case raises `ClientException` 121137. Connecting to a real server is the next item's; what this one needs is that the unchecked case gets past the factory.
- The error dialog raised once on purpose — `WindowsClient.exe -bogus` is enough, since an unrecognised argument raises `ClientException` through `Session.HandleException` — so that the surface every other failure in the client is seen through has been seen working.
- `Application.HighDpiMode` observed as `DpiUnaware`, by running on a scaled display and seeing the client scaled by Windows rather than drawn small, or by a debugger.

Two cautions for the by-hand pass. **Starting the client touches the user's profile**: it reads `Aliases.config` from `%ProgramData%\Alphora\Dataphor\4\` and `%AppData%\Alphora\Dataphor\4\` and creates those folders if they are absent. Both paths are major-version-specific since `host-instance-directory`, so a 3.x installation on the same machine is untouched — confirmed on a machine that has one — and the migration notes already carry the "copy your 3.x `Aliases.config`" entry. **And this repository is public**: do not paste an alias name, host name or instance name from any machine's alias list into the handoff, the ticket or a commit message. Describe what you did generically.

Build first and run the one suite that compiles against the library underneath:

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build
```

Nothing in the test suite references this program, and no coverage manifest entry changes, so that is the whole targeted set; CI runs everything in both configurations after the stage commits.

## Edge cases & interactions

- **The in-process alias is the feature this ticket exists for.** Three paths go through `ServerConnection`: embedded in-process (`new Server.Server()`), non-embedded in-process (the `BuildCall` seam plus network endpoints), and out-of-process. The first and second both need a catalog store assembly in the `.deps.json`, which is why all three stores are referenced; the second additionally needs the registration line. Verified by hand with the check box both ways; `test-ui-smoke` automates the rest.
- **`BuildCall` is a process-wide static.** Installing it twice is harmless, and a test that replaces it must restore it — the class comment says so. Nothing here replaces it; the only risk is installing it *after* something can connect, so it goes above the command-line parsing, next to `EnableVisualStyles`. Verified by inspection of `Start.Main`'s order.
- **`Start.Main` is the client's only exception boundary.** `SetUnhandledExceptionMode(CatchException, true)`, the `Application.ThreadException` handler and the `catch (AbortException)`/`catch (Exception)` pair around the whole body all funnel into `Windows.Session.HandleException`. Leave all four alone; the one-line insertion must not move inside the `try`, or a failure to build a host would be reported as an application error rather than a start-up one. Verified by raising the dialog on purpose.
- **The ASP.NET Core shared runtime becomes a run-time requirement of the client.** It already was, through `DAE.Client`'s reference to the server assembly (`ui-client-layering` left a tripwire saying so); referencing `Server.Hosting` makes it unmistakable. Every .NET SDK and ASP.NET Core runtime install provides it, and `installer-clickonce-client` is where it has to appear in a prerequisite list. Verified by the project file's comment; a self-contained publish is WS9's problem.
- **Deleting the application manifest changes the embedded Win32 manifest.** The SDK substitutes its own default, which declares the same execution level; what is lost is the dead permission-set block. If a deployment inspected the manifest, that is a visible change — it goes in the migration notes. Verified by starting the executable (a manifest mistake shows as a start-up failure, not a subtle one).
- **No `DAERegister` and no registered class names.** This program declares no D4 class, so nothing in a catalog names it and no `.d4l` lists it. Verified by inspection of `Properties/AssemblyInfo.cs`.
- **The layout's `bin\` gains an executable and its two JSON files.** `Layout.csproj` already handles that shape for `DAEServer.exe` and `DAEService.exe`; the reference needs `SkipGetTargetFrameworkProperties="true"` because the project is `net10.0-windows` and the layout project stays `net10.0`. Verified by the build, which fails the layout step if a `.d4l` or a file is missing.

- **The layout does not carry `ICSharpCode.TextEditor.dll`, and this is the ticket where that starts to matter.** Found by `ui-windows-client-assembly`, measured 2026-11-29: `Frontend.Client.Windows` references that file as a loose `Reference` with a `HintPath` into `external\`, so the SDK copies it next to that project's own output (`artifacts/bin/Frontend.Client.Windows/debug/` has it) but the runtime layout's `bin\` does not (109 files, none of them it). `GetDataphorLayoutItems` in `Directory.Build.targets` returns a project's own output plus its *package* runtime files, and a loose assembly reference is neither. Nothing is wrong today - no executable in the layout's `bin` needs the file - but this item puts `WindowsClient.exe` there, and the moment someone opens a form with a `texteditor` element from the layout it fails with `FileNotFoundException`. The fix is a change to shared build machinery (carry a project's non-package copy-local references too), so weigh it against doing nothing until `ui-editor-and-docking` replaces the binary - if that item makes it a package, the layout carries it with no machinery change at all, and the right answer here may be a line in the handoff rather than a change. Whichever way it goes, say so: a client that ships without a run-time dependency is worse than one that is known not to ship yet.

## Migration notes

`docs/migration-notes.md`, in the same commit:

- *Forms and the Windows client*: `WindowsClient.exe` is a .NET 10 program; `app.config` is gone (its three settings were a GC mode that is now the default, a remoting element and a `supportedRuntime` declaration) and so is the application manifest, whose execution level the SDK's default manifest declares identically and whose permission-set block was code-access security the runtime does not honour. An in-process connection alias with "Embedded" unchecked works again. DPI behaviour is unchanged: the client is still DPI-unaware and is still scaled by Windows.
- *Building from source*: the program is an SDK-style `net10.0-windows` project built with `dotnet build Dataphor.slnx`, and the executable ships in the runtime layout's `bin` beside the host executables rather than in a shared `bin` folder. Follow the wording of the `Frontend.Client` entry.
- Note that the ClickOnce `PublishFile` list and the partial-trust `TargetZone` are gone and that WS9 rebuilds the deployment, so a site that republishes the client today has nothing to republish from yet.

## TODO

- Convert `Frontend.Client.Windows.Executable.csproj` to SDK style per the section above; trim `Properties/AssemblyInfo.cs`.
- Delete `app.config` and `Properties/app.manifest`.
- Add the `DataphorServiceHostFactory.BuildCall` line to `Start.Main`.
- Add the project to `Dataphor.slnx` (the `/windows/` folder), the layout's Bin list with `SkipGetTargetFrameworkProperties="true"`, and `WindowsClient` to `areas.json`'s `reported` list.
- Build both configurations from `Dataphor.slnx`; confirm 0 errors and no `NU1902` from restore.
- Decide the `ICSharpCode.TextEditor.dll` question above and record the decision.
- Run `dotnet test tests/UI.Tests --no-build`.
- Start the client by hand and do the four things listed under *Verification*; write what was clicked into the handoff, with no machine-specific names in it.
- Write the migration notes and the plan's "Done" text for this work item, and update the WS6 work-item row and gate G3's first half with what is and is not proved.
