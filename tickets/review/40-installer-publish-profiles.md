description: The build now produces the complete folder of files that gets installed on a customer machine, carrying its own copy of .NET so the machine needs no runtime installed first.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, Directory.Build.targets, tools/coverage-report/areas.json, AGENTS.md, docs/architecture/on-disk.md, docs/modernization-plan.md
difficulty: medium
----
# What landed

A second output folder beside the runtime layout: **`artifacts/image/<debug|release>/`**, the tree the installer will package.

```
artifacts/image/<debug|release>/
  bin/                  all seven shipped programs, every assembly they need, and the .NET runtime itself
  Libraries/<Name>/      35 library folders, copied from the runtime layout
  docs/                  the product's user-facing documentation, as Markdown
  LICENSE
```

Build it by naming its project; it is deliberately **not** in `Dataphor.slnx`, so no ordinary build or test run pays for it:

```
dotnet build installer/image/InstallImage.csproj -c Release
```

**Measured 2026-12-01, both configurations identical in shape: 1,590 files, 231 MB.** `bin/` 480 files and 218 MB; `Libraries/` 524 files and 10 MB across 35 libraries; `docs/` 585 files and 3.1 MB. No `.pdb` files, no satellite assemblies, no `runtimes/<rid>/` subtrees. A clean image build takes about 45 s, an incremental one about 17 s.

## Files

- **`installer/image/InstallImage.csproj`** (new) — the whole item. Modelled on `tools/layout/Layout.csproj`: a confinement guard on the output folder, a mirrored tree (what the build did not put there is deleted), a `Clean` hook, and build errors instead of silent gaps. Four item lists a later change touches: `DataphorImageProgram` (the seven executables), `DataphorImageDocFolder` and `DataphorImageDocFile` (what of `docs/` ships), and a `ProjectReference` to `Layout.csproj`.
- **`Directory.Build.targets`** — `DataphorImageDir` beside `DataphorLayoutDir`; a new `GetDataphorImageItems` target that returns the files a self-contained publish of a project would produce (the counterpart of `GetDataphorLayoutItems`); and `RuntimeIdentifiers=win-x64` for every executable in the repository (see *Two decisions the ticket did not foresee*).
- **`tools/coverage-report/areas.json`** — `InstallImage` added to `ignored`, beside `Layout`.
- **`AGENTS.md`** — an **Install image** paragraph after **Runtime layout**, and one line in the converting checklist: a new executable goes in the image's `DataphorImageProgram` list too.
- **`docs/modernization-plan.md`** — the `installer/` row of the target tree, the "does not exist yet" sentence, and the `installer-publish-profiles` row marked **Done** with the figures.
- **`docs/architecture/on-disk.md`** — the two rows that could not both be true are corrected: the binaries are in `<install>\bin\`, `Libraries\` is its *sibling* and why, and the claim that library assemblies are built *into* the library folders is gone.

No migration note: nothing an application, a deployment script or a C# extension can observe changes. `installer-msi` writes the entry for the installed tree.

## Two decisions the ticket did not foresee

Both were forced by measurement, and both are recorded at their code site.

**Seven assemblies ship in two shared frameworks at once, so the frameworks are ranked.** `Microsoft.VisualBasic.dll`, `System.Drawing.dll` and `WindowsBase.dll` are type-forwarding facades in `Microsoft.NETCore.App` and the real implementations in `Microsoft.WindowsDesktop.App` — the facade `WindowsBase.dll` is 16 KB at assembly version 4.0.0.0, the implementation 2.1 MB at 10.0.0.0. Four more (`System.Diagnostics.EventLog.dll`, `System.Diagnostics.EventLog.Messages.dll`, `System.Security.Cryptography.Pkcs.dll`, `System.Security.Cryptography.Xml.dll`) are in both `Microsoft.AspNetCore.App` and `Microsoft.WindowsDesktop.App` at the same assembly *and* file version, differing only in build metadata. One `bin/` can hold one copy of each, so `_DataphorComputeImage` ranks the frameworks most-derived-first (Desktop, then ASP.NET Core, then the base framework), the way `Layout.csproj` ranks a private package's runtime identifiers. Anything that still collides is a real version disagreement and fails the build.

This is also why the project **does not call the `Publish` target**, which is what the implement ticket described. Seven publishes into one folder each overwrite what the one before them wrote, so which copy of those seven files survives depends on the order the programs are listed in. Instead each program is asked for its publish *file list* (`GetDataphorImageItems`), the seven lists are merged and ranked, and one `Copy` task writes the whole image. One writer, no staging folder, no `.pdb` written-then-deleted — and the result is order-independent by construction rather than by inspection.

**Every executable now declares `RuntimeIdentifiers=win-x64`.** Without a win-x64 target in a program's assets file the image build fails with `NETSDK1047`, and restoring for the runtime identifier *from inside* the image build does not fix it: `dotnet build` has already restored that project without a runtime identifier in the same process, and the same build still fails (reliable whenever the implicit restore actually runs, i.e. after any edit to a project in the graph; a child `dotnet restore` process does not help either). The property is set once, in `Directory.Build.targets`, conditioned on `OutputType`. It is the plural property, which only tells restore what to resolve — **verified that an ordinary build is unaffected: the runtime layout is byte-for-byte identical across the change (808 files), and the whole test suite passes.** Libraries need nothing: a self-contained publish does not pass its runtime identifier down to a referenced project.

# How to verify

## Build and smoke

```
dotnet build installer/image/InstallImage.csproj -c Debug
dotnet build installer/image/InstallImage.csproj -c Release
dotnet build Dataphor.slnx -c Debug          # unchanged; the image is not in it
```

From either image, with `Libraries/` copied to a scratch folder and `DATAPHOR_INSTANCE_DIRECTORY` pointed at another one (so the machine's instance list is untouched):

| Command | Expected |
|---|---|
| `bin\dataphor.exe --version` | `4.0.0-preview+<commit>` |
| `bin\dataphor.exe d4 eval "1+1" --in-process --library-directory <copy>` | `2` — the engine, its catalog store and the library resolver all work from the image |
| `bin\DAEServer.exe -bogus` | the usage line, exit 1 |
| `bin\D4Runner.exe /?` | the option list |
| starting `WindowsClient.exe`, `DAEConfigUtil.exe`, `Dataphoria.exe` | each stays alive — a wrong `WindowsBase.dll` would kill them at load |

All ran green in both configurations. `%ProgramData%\Alphora` was not touched.

## The guards, each exercised by breaking it

| Case | How it was checked | Result |
|---|---|---|
| A project in the layout's `bin/` that no shipped program reaches | removed `Dataphoria` from `DataphorImageProgram` and built | build failed naming the 12 missing files — `Dataphoria.exe`, the five `*.xshd` syntax definitions, both docking assemblies and `Alphora.Dataphor.DAE.Client.Provider.dll` (which reaches the layout's `bin/` only through the IDE) |
| Publish order | reversed the program list and rebuilt | file list, sizes **and every one of the 480 `bin/` files' SHA-256** identical |
| Incremental, nothing changed | built twice, compared path, size and timestamp | no file rewritten |
| Incremental, source changed | appended a comment to `src/hosts/Cli/Program.cs`, built, reverted, built | the image's `dataphor.dll` changed and changed back, byte for byte |
| `dotnet clean` | cleaned the image project | `artifacts/image/<config>` gone |
| Two different files for one destination | fired for real during development, before the framework ranking existed | names both source paths |

## Tests

No new automated test. Under this project's testing rule the item ports no behaviour and changes none: it is build machinery, and what could break is checked by the build itself (the layout-superset guard, the destination-collision error, the `.d4l` check it inherits from the layout) or by the smoke run above. `installer-test` is where the installed result gets a fixture.

`Directory.Build.targets` is edited, which the project rules call cross-cutting, so **all five part commands from the *Agents run the suite in parts* section of `AGENTS.md` were run** after `dotnet build Dataphor.slnx -c Debug`. **Every part passed, 0 failures:**

| Part | Result |
|---|---|
| 1 (`Dataphor.slnx`, fixtures outside `A`–`N`) | Common.Tests 18 passed; UI.Tests 216 passed; DAE.Server.Tests 848 passed, 35 skipped |
| 2 (`[ABD-N]` fixtures) | 314 passed, 28 skipped |
| 3 (`C` fixtures, not `CoverageScripts`) | 285 passed, 1 skipped |
| 4 (coverage scripts `A`–`R`) | 72 passed, 11 skipped |
| 5 (coverage scripts after `R`) | 52 passed, 9 skipped |

Documentation checks pass: `tools/docs-size-check` (42 files, 0 over the limit), `tools/docs-link-check` (3,975 links, 0 errors), `tools/docs-migration-notes` (243 entries, 0 errors).

# Known gaps and things to weigh

- **`RuntimeIdentifiers` is a repository-wide setting serving one project.** It is in `Directory.Build.targets` under an `OutputType` condition rather than in the seven executables, so a new executable needs no extra step. Verified harmless (layout identical, suite green), but it is the one place where an installer concern reaches every build; worth a second opinion on where it belongs.
- **The Desktop-over-ASP.NET-Core half of the framework ranking is arbitrary, though safe.** For the four files both of those frameworks ship, the assembly and file versions are equal and only build metadata differs, so either copy works; the Desktop-over-base half is load-bearing and measured. If the two frameworks ever diverge in version for one of those files, the ranking will silently prefer Desktop rather than failing. A reviewer may prefer the destination check to compare `AssemblyVersion` metadata instead of trusting the rank; `ResolvedFileToPublish` carries it.
- **The image carries the sample and test-framework libraries** (`Sample.*`, `TestFramework.*`, `LibraryLoadingProbe`), because `Libraries/` is copied from the layout wholesale and the layout combines `libraries/`, `samples/` and `tests/libraries/`. 3.1 shipped them too (`Setup/Files.wxs` names `TestFramework` 249 times and `Sample` 166), so this matches the installed tree being replaced, and a second list here would be a second definition of what a library folder is. **`installer-msi` decides which feature installs which.** Parked as a `NOTE:` at the copy site.
- **`bin/` holds eight executables, not seven**: `createdump.exe` comes with the self-contained runtime. `installer-msi` should not give it a shortcut.
- **`dotnet clean` on the image also cleans the runtime layout**, because the layout is a project reference. Expected, and the same thing the layout project does for itself, but surprising the first time.
- **The programs are built sequentially**, not in parallel: the WPF markup compiler builds a referenced `UseWPF` project through a generated temp project whose intermediate folder is the referenced project's own, so two programs reaching `Frontend.Client.Windows` at once fail with `CS2001` on `GeneratedInternalTypeHelper.g.cs` (hit for real during development). That is most of the 45 s clean build; if image build time ever matters, this is the thing to attack, and the obstacle is an SDK behaviour rather than anything here.
- **Nothing automatically checks that the image actually runs.** The smoke table above was done by hand. `installer-test` owns that; until then a change to the ranking or to the program list can produce a tree that builds and does not start.
- **The documentation folder is an allow-list**, so a *new top-level folder* under `docs/` is left out until it is named in `DataphorImageDocFolder` — deliberate (this repository's own documents must not ship), but it means `installer-msi` and WS8 should re-read that list when they add a user-facing section. Pages added *inside* the four listed folders are picked up by glob with no action.
- **One unexplained failure early on, before the `RuntimeIdentifiers` fix**: an image build failed with `NETSDK1047` once in circumstances I could not reproduce at the time. The deterministic reproduction found later (an edit to a project in the graph, so the implicit restore runs) explains it, and the fix addresses that cause. Called out in case a reviewer sees `NETSDK1047` from a different direction.
