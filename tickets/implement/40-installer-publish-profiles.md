description: Make the build produce the complete folder of files that gets installed on a customer machine, carrying its own copy of .NET so the machine needs no runtime installed first.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, tools/layout/Layout.csproj, Directory.Build.targets, tools/coverage-report/areas.json, AGENTS.md, docs/architecture/on-disk.md, docs/modernization-plan.md
difficulty: medium
----
# The install image

WS9's first work item. The build already assembles a **runtime layout** - `artifacts/layout/<debug|release>/`, with `bin/` and `Libraries/<Name>/` - which is what tests and local runs use. That layout is *framework-dependent*: every executable in it needs the .NET 10 and ASP.NET Core 10 shared runtimes installed on the machine, and the three Windows programs need the Windows Desktop one as well. Decision D10 of the plan says the installer ships a **self-contained** publish instead, so that a locked-down machine needs nothing installed first.

This item adds the second folder the build produces: the **install image**, the exact tree the installer packages. `installer-msi` consumes it; nothing else does.

## What the image is

```
artifacts/image/<debug|release>/
  bin/                  the seven executables, every assembly they need, and the .NET runtime itself
  Libraries/<Name>/     each shipped library's files, as the layout has them
  docs/                 the documentation set (see "The documentation folder")
  LICENSE
```

`bin/` and `Libraries/` as *siblings* is not a free choice. `ServerConfiguration.DefaultInstance` (`src/engine/Server/Server/ServerConfiguration.cs`) sets a new instance's library directory to `PathUtility.GetInstallationDirectory()` plus `Libraries`, and `GetInstallationDirectory` is one level above the folder the running program sits in (`src/engine/Base.Windows/PathUtility.cs`). So an installed server started for an instance the machine does not yet know registers that instance with `<install>\Libraries` as its library directory - which only resolves if the binaries are one level down. The runtime layout has exactly that shape, which is why the image copies it rather than inventing another one.

## How bin/ is produced, and why that is enough

One `dotnet publish -r win-x64 --self-contained true` per executable, all seven into the same `bin/`.

**Measured 2026-12-01, Debug, .NET SDK 10.0.204.** Publishing `DAEServer`, `WindowsClient`, `Dataphor.Cli`, `DAE.Service`, `D4Runner`, `Dataphoria` and `DAE.Service.ConfigurationUtility` one after another into one folder produces 519 files and 255 MB; all seven start from it; `dataphor d4 eval "1+1" --in-process` against a copy of `Libraries/` answers `2`, so the engine, its catalog store and the library resolver all work from that folder. They coexist because each program keeps its own `.deps.json` and `.runtimeconfig.json` and they share one set of framework files - the whole solution is one framework version under central package management, so no two publishes disagree about a file. The runtime files the seven contribute are the union of three shared frameworks (`Microsoft.NETCore.App`; `Microsoft.AspNetCore.App`, which every server host needs because CoreWCF's net.tcp listener runs on Kestrel; `Microsoft.WindowsDesktop.App` for the three Windows programs), which is what the deployment needs anyway.

**Also measured, and the reason the next paragraph exists.** That `bin/` is a superset of the runtime layout's `bin/`: comparing the two, the only entry the layout has and the image lacks is `runtimes/`, and that is correct - a self-contained `win-x64` publish flattens the runtime-specific assets (`SQLite.Interop.dll`, `Microsoft.Data.SqlClient.SNI.dll`, the `win/lib/net*` assemblies) into the folder root and drops the other platforms', where the layout keeps the `runtimes/<rid>/...` subtrees a framework-dependent `.deps.json` expects.

The superset relation holds **because every project in `Layout.csproj`'s Bin list is in the reference closure of at least one of the seven executables**. Nothing enforces that. A class library added to that list and referenced by no executable would be in the layout and silently absent from the installed product. So:

> The image project **fails the build** when the layout's `bin/` holds a file the image's `bin/` does not, ignoring `runtimes/` and `*.pdb`. This is the guard `Layout.csproj` already applies to a library's `.d4l` file list, applied one level out.

## Decisions settled here

**Satellite assemblies are dropped.** `SatelliteResourceLanguages=en` on every publish. Measured 2026-12-01: the thirteen language folders (`cs`, `de`, `es`, `fr`, `it`, `ja`, `ko`, `pl`, `pt-BR`, `ru`, `tr`, `zh-Hans`, `zh-Hant`) are 351 files and 35 MB of the 255 MB image, almost all of them Roslyn's (`ui-scriptaction-roslyn` measured 39 of them at 10.50 MiB). Dataphor has no localized resources of its own and every string it shows is English; the only visible effect is that a framework or compiler message surfaced through a Dataphor error is English on a non-English Windows, which is what this product has always shown. Set it on the publish rather than in the projects, so the runtime layout keeps everything and only the deployment is trimmed. Reversing the decision is deleting the property.

**Debug symbols are not shipped.** The old installer's harvested file list (`Setup/Files.wxs`, 867 files) contains no `.pdb`, so this matches 3.1 and keeps 26 files out of the image. Do not reach for `DebugType=none`: that changes the build. The image excludes `*.pdb` when it takes the published files.

**Neither trimming nor ReadyToRun nor single-file.** Trimming cannot work here at all - the engine resolves catalog stores, device classes and library classes by name through reflection (`Type.GetType`, `DAERegister`), so a trimmer would remove exactly the types the product loads at run time. ReadyToRun and single-file are open to a later ticket if start-up time ever matters; neither is measured and neither is needed to ship.

**The image is built by its own project, and `Dataphor.slnx` does not carry it.** A 255 MB publish per configuration inside `dotnet build Dataphor.slnx` would be paid by every build in the repository, including every build an agent runs while working a ticket, and `dotnet test Dataphor.slnx` would have to step around it. The image and the MSI are built by naming their project (`dotnet build installer/image/InstallImage.csproj -c Release`), and CI builds them in a job of their own so that they cannot rot - `installer-msi` adds that job. The rest of D10, "built by `dotnet build`" rather than by a vendored toolset and a hand-written MSBuild task, holds either way. Say so in the project's own comment, so the next reader does not take the absence from the solution for an oversight.

## The documentation folder

The MSI's Documentation feature installs the user-facing set as Markdown: `docs/users-guide/`, `docs/developers-guide/`, `docs/reference/`, `docs/glossary.md`, `docs/bibliography.md`, `docs/README.md` and `docs/images/`. Measured 2026-12-01: 582 files, about 4.6 MB. Not `docs/architecture/`, `docs/contributing/`, `docs/migration-notes*` or `docs/modernization-plan*`, which are this repository's documents and not the product's.

Markdown rather than a rendered form, because no rendered form exists and inventing one is not this item's work; a reader opens the files in any editor or on the project's web pages. `feat-ws8-documentation-later` holds pointing the IDE's Help menu at this folder.

## Shape of the project

`installer/image/InstallImage.csproj`, modelled closely on `tools/layout/Layout.csproj` - read that file first; it is the precedent for every mechanism here (a `ProjectReference` per contributing project with `ReferenceOutputAssembly=false`, a target after `Build`, a guarded output directory, a mirrored folder, build errors instead of silent gaps).

- `DataphorImageDir`, beside `DataphorLayoutDir` in the root `Directory.Build.targets`: `$(ArtifactsPath)\image\$(Configuration.ToLowerInvariant())\`. Consumers read the property; nobody spells the path.
- A `ProjectReference` to `tools/layout/Layout.csproj`, so the layout is assembled first: the image copies `Libraries/` from it, which keeps one definition of what a library folder holds, the `.d4l` file-list check included.
- A `DataphorImageProgram` item per executable, each naming its project. Seven today; that list is what a later executable is added to.
- One `MSBuild` task call per program, `Targets="Publish"`, with `RuntimeIdentifier=win-x64`, `SelfContained=true`, `SatelliteResourceLanguages=en` and `PublishDir=$(DataphorImageDir)bin\`. Publishing straight into the image folder is what was measured; a per-program staging folder would only add a copy.
- `Libraries/`, `docs/` and `LICENSE` copied with the mirror-and-delete treatment the layout uses, confined to `artifacts\image\` by the same kind of guard `_DataphorCheckLayoutDir` applies.
- The empty `InstallImage` assembly goes in the `ignored` group of `tools/coverage-report/areas.json`, where `Layout` already is.

## Edge cases & interactions

- **A Bin-list project no executable references.** The guard above. Verify it by temporarily removing one `DataphorImageProgram` entry, checking that the build fails and names the files that went missing, and putting it back.
- **Publish order.** The seven publishes write the same framework files. Prove the result does not depend on the order: build the image, record the file list with sizes, reverse the program list, build again, compare. If it ever differs, the cause is a version disagreement between two projects and the build must fail rather than let the last publish win.
- **An incremental build.** The image must not keep a file from a previous build and must not re-publish everything every time. Check both: build twice and confirm the second is quick and the tree unchanged; then change a source file, build, and confirm the tree follows.
- **`dotnet clean`.** The layout removes its folder after `Clean`; the image does the same, through the same confinement guard.
- **A library folder a server has written into.** `Layout.csproj`'s own comment warns that a server pointed at the layout rewrites `.d4l` files and creates folders there, and that it copies untracked files. The image copies from the layout, so a developer who has run a server against the layout can carry that into an image. The mirror step covers created folders; say in the project comment that a release image is built from a clean checkout.
- **The `docs/` set drifting.** A page added under `docs/users-guide/` must reach the image without anyone remembering: copy by directory glob, never by a file list.
- **Both configurations.** The image must build in Debug and Release. Release is what ships; Debug is what a developer tests the MSI with.
- **`%ProgramData%` is untouched.** Nothing here creates an instance, writes an instance list or reads the machine's configuration - checked by inspection of the project file, which copies files and does nothing else.

## How it is verified

- `dotnet build installer/image/InstallImage.csproj -c Debug` and `-c Release`, both clean.
- From the Debug image, with `Libraries/` copied to a scratch folder and `DATAPHOR_INSTANCE_DIRECTORY` pointed at another one: `bin\dataphor.exe --version`; `bin\dataphor.exe d4 eval "1+1" --in-process --library-directory <copy>`; `bin\DAEServer.exe -bogus`, which must print its usage line; `bin\D4Runner.exe /?`. Record the file count and total size of both configurations in the handoff.
- Build `Dataphor.slnx` to confirm nothing in it changed, and run the tests that cover what this item touches. The root `Directory.Build.targets` is edited, so this is one of the cases the project rules call cross-cutting: run the five part commands from the **Agents run the suite in parts** section of `AGENTS.md`, and say so.
- No new automated test. Under this project's testing rule this item ports no behaviour and changes none: it is build machinery, and what could break is checked by the build itself (the layout-superset guard) or by the smoke run above. `installer-test` is where the installed result gets a fixture.

## TODO

- Read `tools/layout/Layout.csproj` and the `GetDataphorLayoutItems` target in the root `Directory.Build.targets` end to end before writing anything.
- Add `DataphorImageDir` to the root `Directory.Build.targets`, beside `DataphorLayoutDir`, with a comment naming who writes there.
- Write `installer/image/InstallImage.csproj`: the program list, the publish calls, the `Libraries/`, `docs/` and `LICENSE` copies, the confinement guard, the mirror step, the `Clean` hook, and the layout-superset check as a build error.
- Add `InstallImage` to the `ignored` group of `tools/coverage-report/areas.json`.
- Build both configurations; run the smoke commands from the Debug image; measure file count and size for both.
- Prove the order-independence, incremental and superset cases from *Edge cases & interactions*.
- Document it: a paragraph in `AGENTS.md` beside **Runtime layout** saying what the image is, where it is, how to build it and that the solution deliberately does not; the `installer/` row of the repository-layout table in `docs/modernization-plan.md`; and the `installer-publish-profiles` row of the WS9 table marked **Done** with the figures.
- Correct `docs/architecture/on-disk.md`. Its table says `<install>\` holds the binaries *and* `<install>\Libraries\<Name>\` the libraries, which cannot both be true - `Libraries` is a sibling of the binaries' folder, in 3.1's installation and in the image alike. Name the two folders as they are, and drop the claim that library assemblies are built into the library folders, which has not been true since the SDK conversion. Re-run `python tools/docs-size-check/check_size.py`.
- No migration note: nothing an application, a deployment script or a C# extension can observe changes here. `installer-msi` writes the entry for the installed tree.
