description: The build now produces the complete folder of files that gets installed on a customer machine, carrying its own copy of .NET so the machine needs no runtime installed first.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, Directory.Build.targets, tools/coverage-report/areas.json, AGENTS.md, docs/architecture/on-disk.md, docs/modernization-plan.md
----
# Install image — landed

A second output folder beside the runtime layout: **`artifacts/image/<debug|release>/`**, the tree the installer will package.

```
artifacts/image/<debug|release>/
  bin/                   all seven shipped programs, every assembly they need, and the .NET runtime itself
  Libraries/<Name>/      35 library folders, copied from the runtime layout
  docs/                  the product's user-facing documentation, as Markdown
  LICENSE
```

Build it by naming its project; it is deliberately **not** in `Dataphor.slnx`, so no ordinary build or test run pays for it:

```
dotnet build installer/image/InstallImage.csproj -c Release
```

**Measured 2026-12-01 after the review's one content change, both configurations identical in shape: 1,589 files, 231 MB.** `bin/` 480 files and 218 MB; `Libraries/` 524 files and 10 MB across 35 libraries; `docs/` 584 files and 3.0 MB. No `.pdb` files, no satellite assemblies, no `runtimes/<rid>/` subtrees. A clean image build takes about 45 s, an incremental one about 18 s.

The implement stage is commit `ticket(implement): installer-publish-profiles`; the developer-facing description is the **Install image** paragraph of [AGENTS.md](../../AGENTS.md), and the installed tree's shape is in [docs/architecture/on-disk.md](../../docs/architecture/on-disk.md).

## What is where

- **`installer/image/InstallImage.csproj`** (new) — the whole item, modelled on `tools/layout/Layout.csproj`: a confinement guard on the output folder, a mirrored tree (what the build did not put there is deleted), a `Clean` hook, and build errors instead of silent gaps. Four item lists a later change touches: `DataphorImageProgram` (the seven executables), `DataphorImageDocFolder` and `DataphorImageDocFile` (what of `docs/` ships), and a `ProjectReference` to `Layout.csproj`.
- **`Directory.Build.targets`** — `DataphorImageDir` beside `DataphorLayoutDir`; a `GetDataphorImageItems` target returning the files a self-contained publish of a project would produce (the counterpart of `GetDataphorLayoutItems`); and `RuntimeIdentifiers=win-x64` for every executable in the repository.
- **`tools/coverage-report/areas.json`** — `InstallImage` added to `ignored`, beside `Layout`.
- **`AGENTS.md`**, **`docs/modernization-plan.md`**, **`docs/architecture/on-disk.md`** — the install image documented, the plan's work-item row marked done, and the two `on-disk.md` rows that could not both be true corrected (the binaries are in `<install>\bin\`, `Libraries\` is its *sibling*, and the claim that library assemblies are built *into* the library folders is gone).

No migration note, and the review agreed: nothing an application, a deployment script or a custom C# extension can observe changes. The image folder is a build artifact no deployment references yet, and `RuntimeIdentifiers` is set by this repository's own `Directory.Build.targets`, so a custom extension built outside the tree never sees it. `installer-msi` writes the entry for the installed tree.

## Two decisions the work item had to settle that the plan did not foresee

**Seven assemblies ship in two shared frameworks at once, so the frameworks are ranked.** `Microsoft.VisualBasic.dll`, `System.Drawing.dll` and `WindowsBase.dll` are type-forwarding facades in `Microsoft.NETCore.App` and the real implementations in `Microsoft.WindowsDesktop.App` — the facade `WindowsBase.dll` is 16 KB at assembly version 4.0.0.0, the implementation 2.1 MB at 10.0.0.0. Four more (`System.Diagnostics.EventLog.dll`, `System.Diagnostics.EventLog.Messages.dll`, `System.Security.Cryptography.Pkcs.dll`, `System.Security.Cryptography.Xml.dll`) are in both `Microsoft.AspNetCore.App` and `Microsoft.WindowsDesktop.App` at the same assembly *and* file version, differing only in build metadata. One `bin/` can hold one copy of each, so the frameworks are ranked most-derived-first (Desktop, then ASP.NET Core, then the base framework). Anything that still collides is a real version disagreement and fails the build.

This is also why the project **does not call the `Publish` target**. Seven publishes into one folder each overwrite what the one before them wrote, so which copy of those seven files survives would depend on the order the programs are listed in. Instead each program is asked for its publish *file list*, the seven lists are merged and ranked, and one `Copy` task writes the whole image — order-independent by construction rather than by inspection.

**Every executable declares `RuntimeIdentifiers=win-x64`.** Without a win-x64 target in a program's assets file the image build fails with `NETSDK1047`, and restoring for the runtime identifier from *inside* the image build does not fix it: `dotnet build` has already restored that project without a runtime identifier in the same process. The property is set once, in `Directory.Build.targets`, conditioned on `OutputType`. It is the plural property, which only tells restore what to resolve; an ordinary build is unaffected and the runtime layout is byte-for-byte identical across the change.

## Review findings

The implement diff was read before the handoff. Everything below was checked by building and running the thing, not by reading the handoff's claims back.

### What was checked

- **Both configurations built, Debug from a cold `dotnet clean`.** 45.2 s clean, 18.5 s incremental, 1,589 files and 231 MB in each, identical in shape. `dotnet clean` on the image removes `artifacts/image/<config>` (and the runtime layout with it, as the handoff says).
- **Every guard exercised by breaking it.** The confinement guard refuses `-p:DataphorImageDir=C:\Temp\evil\` with the intended message. The mirror deletes planted files in `bin\` and in `docs\` on the next build and leaves the empty folder, which is what its `NOTE:` says. The layout-superset guard and the two-files-for-one-destination error were re-read rather than re-broken; the implementer broke both for real and named what they printed.
- **The hole the superset guard leaves was measured rather than trusted.** That check excludes `runtimes\**` on the layout side, so nothing verifies the handoff's claim that a file under `runtimes\` in the layout is either at the root of the image or rightly absent — and that is exactly where the native files live whose absence would break the SQL Server and SQLite stores at run time. All 15 files under the layout's `bin\runtimes\` were resolved by name against the image's `bin\` root: every one is present, `Microsoft.Data.SqlClient.SNI.dll` and `SQLite.Interop.dll` included.
- **The image actually runs.** `dataphor.exe --version` prints `4.0.0-preview+e9f2b078…`; `dataphor.exe d4 eval "1+1" --in-process --library-directory <copy>` prints `2`, so the engine, its catalog store and the library resolver all work from the image; `DAEServer.exe -bogus` prints the usage line and exits 1; `WindowsClient.exe`, `DAEConfigUtil.exe` and `Dataphoria.exe` each stay alive for nine seconds, which a wrong `WindowsBase.dll` would prevent. Run with `DATAPHOR_INSTANCE_DIRECTORY` and a `Libraries\` copy in a scratch folder; `%ProgramData%\Alphora` untouched.
- **The framework ranking produced the right files**, not merely a build that succeeded: `WindowsBase.dll` in the image is the 2,176,808-byte implementation at assembly version 10.0.0.0, and all seven ranked names are the Desktop copies. `bin\` holds no subdirectories, 7 `.deps.json` and 7 `.runtimeconfig.json`, and 8 executables (`createdump.exe` is the eighth, from the self-contained runtime).
- **The 218 MB of `bin\` is explained.** The largest files are the three shared frameworks' own; the one surprise, 14.4 MB of Roslyn, is already in the runtime layout's `bin\` and so is a pre-existing dependency rather than anything this item added.
- **`RuntimeIdentifiers` placement.** Checked and kept where it is: `OutputType` is the only signal available, and it is not set when `Directory.Build.props` is evaluated, so the condition cannot live there; seven copies in seven project files plus a checklist line to keep them in step is worse. What the handoff did not say is which projects it actually reaches — four executables the image does not ship (`tests/Dataphor.Benchmarks`, `tests/TestHarness`, `tests/Frontend.Client.WPF.Tests`, `tools/net-spike/EngineCheck`), and none of the projects `dotnet test` runs, which set no `OutputType` at all. That is now in the comment.
- **Documentation read against the new reality**, including the pages the change should have touched: `AGENTS.md`, `docs/architecture/on-disk.md`, `docs/modernization-plan.md`, `docs/migration-notes/building-from-source.md` and `tickets/implement/41-installer-msi.md`. No architecture page owns the build's output folders — `docs/architecture/` never mentions `Layout.csproj` either — so `AGENTS.md` is the right home for the **Install image** paragraph, and the plan's and `on-disk.md`'s edits are correct.
- **Tests.** `dotnet build Dataphor.slnx -c Debug` clean, then two of the five part commands from *Agents run the suite in parts*: part 1 (the whole solution, fixtures outside `A`–`N`) — Common.Tests 18 passed, UI.Tests 216 passed, DAE.Server.Tests 848 passed and 35 skipped — and part 3 (the `C` fixtures, which are where library loading and the catalog are exercised) — 285 passed, 1 skipped. **0 failures.** Not all five: the implementer ran the full five green on this exact commit because `Directory.Build.targets` is cross-cutting, the review's own changes to that file are comment-only, and CI runs the whole suite in Debug and Release on every push. `python tools/docs-size-check/check_size.py` (42 files, 0 over), `tools/docs-link-check` (3,975 links, 0 errors) and `tools/docs-migration-notes` (243 entries, 0 errors) all pass. CI run 46702976791 for the implement commit was still in progress when this stage finished — it is the full-suite check, and the tending agent reads its result.

### Found and fixed in this pass

- **The install image shipped the repository's documentation index, most of whose links lead nowhere.** `docs/README.md` indexes *every* document under `docs/` — the architecture pages, the modernization plan, the migration notes, the contributing pages — and all of those are deliberately left out of the image, by the criterion the project file itself states: those are this repository's documents, not the product's. Measured by resolving every relative link in the shipped pages against the shipped set: **44 of `docs/README.md`'s links point outside it**, so an installed Dataphor's Documentation feature opened on a contents page whose entries mostly lead nowhere. It is dropped from `DataphorImageDocFile`, with the measurement and the reason in the comment above the list. The installed `docs\` folder is now read through the three guides' own `README.md` files; the image is 1,589 files and `docs\` 584, and the figures in `AGENTS.md` and the plan are corrected to match.
- **`AGENTS.md` claimed every `.csproj` in the tree but two is in the solution.** This item added a third, `installer/image/InstallImage.csproj`. Corrected and re-counted (76 `.csproj` files, 26 of them under `legacy/`, 48 in `Dataphor.slnx`, measured 2026-12-01), and `installer-msi`'s TODO line — which told the next agent to correct that count "to one" after it deletes `Setup/` — now says two and names which.
- **The empty-folder `NOTE:` mischaracterized the layout project it cited.** It said the image leaves empty folders behind as "the same gap `Layout.csproj` records for itself"; `Layout.csproj` does in fact remove a stale library folder, because it has the library list to compare against where the image has only the layout's files. The note now states the actual difference, and names the one thing `installer-msi` has to confirm for the gap to stay harmless (that WiX's `<Files Include="...\**" />` yields no component for a folder holding no files) — which is also the revisit condition `Layout.csproj`'s own `NOTE:` names, and installer harvesting is what trips it.

### Filed as an arm on an existing ticket

Nothing new was filed. `tickets/implement/41-installer-msi.md` already names `installer/image/InstallImage.csproj` and already owns the MSI's Documentation feature, so the remaining documentation finding went there as an arm rather than becoming a ticket of its own:

- **Ten links in six of the shipped pages still leave the shipped set** — five into `docs/architecture/`, three to the repository's `AGENTS.md`, one to `docs/migration-notes.md`, one to the plan's appendix B — so they lead nowhere in an installed Dataphor. This is a content decision per link (cite the project's web pages by absolute URL, or ship the page after all), which is why it is not fixed here. The arm also carries the **invariant that retires the class**: `tools/docs-link-check/check_links.py` already takes the folder to check as an argument, so running it over the built image's `docs\` folder in the installer's CI job stops the next page added to the list from quietly bringing a dead link back. It cannot be switched on until those ten links are resolved, which is why the guard travels with them. The arm's second point is that the installed `docs\` folder has no index page of its own now, and whether to write one for the image is the Documentation feature's call.

### Recorded as tripwires, not tickets

- **Half the framework ranking is arbitrary, though safe today.** Desktop-over-base is load-bearing and measured; Desktop-over-ASP.NET-Core is a coin toss, because for the four files those two frameworks both ship the assembly and file versions are equal and only build metadata differs. If a future runtime ships different versions of one of them, the rank prefers Desktop *silently* instead of failing. `NOTE:` at the ranking in `InstallImage.csproj`, naming the fix if it ever matters: compare the `AssemblyVersion` metadata `ResolvedFileToPublish` carries and keep the highest.
- **The programs are built sequentially and that is most of the 45 s clean build.** The obstacle is an SDK behaviour, not anything here: the WPF markup compiler builds a referenced `UseWPF` project through a generated temp project whose intermediate folder is the referenced project's own, so two programs reaching `Frontend.Client.Windows` at once fail with `CS2001`. Already recorded at the site by the implementer; left as it is, since nothing about the image's build time matters yet.

### Checked and found nothing

- **Nothing was found in the MSBuild itself.** The framework ranking, the destination-collision error, the `RemoveDuplicates`/mirror pair and the superset check were each read against `Layout.csproj`'s proven equivalents and then exercised; all four behave as written, and the two item-function idioms (`->Metadata(…)->Distinct()->Count()` and `Remove … MatchOnMetadata`) are the same ones `Layout.csproj` already relies on.
- **No new automated test, and none was added.** Under this project's testing rule the item ports no behaviour and changes none: it is build machinery, and what could break is checked by the build itself — the layout-superset guard, the destination-collision error, the `.d4l` file-list check it inherits from the layout — or by the smoke run above. A test that asserted a file count or an MSBuild item list would restate the implementation. `installer-test` is the work item that turns the installed result into a fixture; the one durable thing worth automating that came out of this review is the docs link-closure check, and it is on `installer-msi` with the links it depends on.
- **No pre-existing test failure to report.** Every test run in this stage passed, so `tickets/.pre-existing-error.md` was not written.

## Known gaps the next work item inherits

- **Nothing automatically checks that the image runs.** The smoke table above was done by hand. `installer-test` owns that; until then a change to the ranking or to the program list can produce a tree that builds and does not start.
- **The image carries the sample and test-framework libraries** (`Sample.*`, `TestFramework.*`, `LibraryLoadingProbe`), because `Libraries/` is copied from the layout wholesale. 3.1 shipped them too, so this matches the installed tree being replaced; **`installer-msi` decides which feature installs which.** Parked as a `NOTE:` at the copy site.
- **`bin/` holds eight executables, not seven**: `createdump.exe` comes with the self-contained runtime, and `installer-msi` should not give it a shortcut.
- **The documentation folder is an allow-list**, so a *new top-level folder* under `docs/` is left out until it is named in `DataphorImageDocFolder` — deliberate, but it means `installer-msi` and WS8 must re-read that list when they add a user-facing section. Pages added *inside* the four listed folders are picked up by glob with no action.
- **One unexplained `NETSDK1047` early in the implement stage**, before the `RuntimeIdentifiers` fix, in circumstances the implementer could not reproduce at the time. The deterministic reproduction found later (an edit to a project in the graph, so the implicit restore runs) explains it and the fix addresses that cause. Recorded in case the error turns up again from a different direction.
