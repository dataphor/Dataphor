description: The installer build used to guess the folder holding the .NET runtime's licence notice and stopped when the guess came out empty on a fresh machine; it now asks the build tools where that runtime actually came from.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, installer/msi/Dataphor.Installer.wixproj
repro: verified
----
## What was wrong

The install image installs the .NET runtime, so it installs the runtime's own `THIRD-PARTY-NOTICES.TXT` beside the product's. `installer/image/InstallImage.csproj` found those two files by assembling a path out of `$(NuGetPackageRoot)` plus the pack's id and version. That property is defined only by `artifacts/obj/InstallImage/InstallImage.csproj.nuget.g.props`, a file the project's own restore writes - so it is empty whenever the project is evaluated before its restore is visible, and the `Exists()` guard then failed with a path that had no folder in front of it. That is every CI run (`artifacts/` is not cached): the Installer workflow was red for eleven runs, from `c30f3cf6` onwards. A developer machine that had built the image once already had the file from the previous run, which is why it passed locally.

The nested shape matters: `DataphorBuildInstallImage` in the wixproj calls the image project twice, once for `Restore` and once for `Build`, with the same global properties - so MSBuild hands both calls **one** evaluation, the pre-restore one, and two task calls do not buy two evaluations.

## What changed

Two files, no C#, no test project, no workflow.

**`installer/image/InstallImage.csproj`**

- `_DataphorGetImagePrograms` makes a second `MSBuild` task call over the same seven programs with `Targets="ResolveFrameworkReferences"` - the SDK's own target - and the same `Properties` expression as the first call, collecting `TargetOutputs` into `_DataphorImageFrameworkReference`. Each returned item carries `RuntimePackName`, `RuntimePackVersion` and `RuntimePackPath`, an absolute path to the pack root.
- `_DataphorComputeImage` builds the two notice paths from `%(RuntimePackPath)`, selected by `RuntimePackName`: into an intermediate item list first, then transformed and `Distinct()`-ed, because there is one returned item per framework reference per program (each pack arrives up to seven times) and a transform plus a `%(...)` condition in one step batches the whole `ItemGroup`.
- A new loud `Error` compares `<id>\<version>` as the SDK resolved it with `<id>\<version>` as the published files report it, and names both sides. The notice now comes from the SDK's answer and the files from the publish, so a difference would install one runtime's notice beside another runtime's files; central package management makes that impossible today.
- Untouched on purpose: the two `Exists()` errors, and the rule that decides *which* packs must have a notice (`_DataphorImageRuntimePackFile` and the unexpected/missing-pack errors, built from the files that actually reached `bin\`). `RuntimePackPath` answers only where a pack is, never whether its files ship.
- The comment block above the two `Exists()` errors is rewritten - it described the derivation that is gone - and the target's own doc comment now says it collects both lists.

**`installer/msi/Dataphor.Installer.wixproj`** - a `NOTE:` tripwire at `DataphorBuildInstallImage` (see below). No behaviour change.

## How it was verified

All on 2026-12-12, on a warm `artifacts/` tree (so the publish was incremental; CI is the cold case).

- **Reproduced first.** `rm -rf artifacts/obj/InstallImage`, then the image project driven through a two-call `Restore`/`Build` harness written outside the repository: the identical CI error, with this machine's pack version - `The .NET runtime's own third-party notice is not at 'Microsoft.NETCore.App.Runtime.win-x64\10.0.8\THIRD-PARTY-NOTICES.TXT'`. 16.6 s.
- **Fixed, from the same state.** Same two steps after the change: build succeeded, 16.7 s. Then the two runtime notice files were *deleted from the image* and the never-restored run repeated, so the copy had to happen: both came back, `THIRD-PARTY-NOTICES-dotnet-runtime.txt` opening `.NET Runtime uses third-party libraries...` and `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt` opening `.NET Core uses third-party libraries...`, with `THIRD-PARTY-NOTICES.txt` and `LICENSE` in place.
- **What the second call costs: nothing measurable.** 16.6 s before against 16.7 s after, from the same never-restored state; and each program's build line appears the same number of times in both logs (`Dataphoria -> ...\release\` and `...\release_win-x64\`, twice in each run), so the identical `Properties` string did keep one evaluation per program and the second call only handed items back.
- **The computed items,** read with `dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -t:_DataphorComputeImage -getItem:...`: one path per pack after collapsing (`...\microsoft.netcore.app.runtime.win-x64\10.0.8`, `...\microsoft.aspnetcore.app.runtime.win-x64\10.0.8`), and both sides of the version check holding exactly `Microsoft.NETCore.App.Runtime.win-x64\10.0.8` and `Microsoft.AspNetCore.App.Runtime.win-x64\10.0.8` - so that check is comparing two populated sets rather than passing vacuously.
- **The real path, the two commands the workflow runs:** `dotnet build Dataphor.slnx -c Release` (16 s, succeeded, the two pre-existing NUnit `CS0618` warnings only), then `rm -rf artifacts/obj/InstallImage` and `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release` - **succeeded, 1 m 58 s, 0 warnings, 0 errors**, MSI at `artifacts/installer/release/Dataphor.msi`.
- **The workflow's remaining checks over the built image.** `python tools/docs-link-check/check_links.py <image>\docs`: 494 files, 3671 links, 0 errors. `python tools/notices-check/check_notices.py <image>`: 55 components, 1002 image files accounted for, 0 findings.
- **Targeted tests:** `dotnet test tests/DAE.Server.Tests -c Release --no-build --filter InstallerPackageTest` with `DATAPHOR_TEST_MSI` pointing at the MSI just built - 9 of 9 passed, among them `ThePackageInstallsTheInstallImage` and `TheThirdPartyNoticesAreInThePackageAndCannotBeDeselected`. That is the one fixture that covers the files changed; no engine, client or UI code is in the diff, so no coverage script is implicated.

## Tests

**No new automated test.** The project's "a bug fix owes its reproduction" rule is met here by a build procedure rather than a fixture, and the reason is the layer: reproducing this needs the image project evaluated with no restore outputs *and* the published file list of seven self-contained programs in hand, which is the expensive thing itself - there is no cheaper layer underneath it. The guard that catches this class already exists and already fired (the two `Exists()` errors, plus `DataphorCheckInstallImage`'s check that all three notice files reached the image, plus `InstallerPackageTest` on the package). What was missing was a build from a never-restored checkout, and the Installer workflow is exactly that on every push. So the regression net is CI.

The new version-mismatch error's item algebra was checked separately with a throwaway MSBuild project (resolved `B\10.0.8` against contributed `b\10.0.9` leaves `B\10.0.8` in the mismatch list; equal ids differing only in case match and leave it empty, so `NuGetPackageId` casing cannot make a false positive). That throwaway is deleted - it tested MSBuild's `Exclude` semantics, not this project.

No migration-notes entry: build plumbing. No installed file changes name or content, no public type or member, no D4 surface, no file format, no error code - nothing an application, a deployment script or a C# extension could notice.

## Tripwires parked

- `installer/msi/Dataphor.Installer.wixproj`, in the comment at `DataphorBuildInstallImage`: a `NOTE:` saying that the two `MSBuild` calls share one evaluation of the image project, so any property the restore itself writes (anything from `InstallImage.csproj.nuget.g.props`, `$(NuGetPackageRoot)` among it) is empty during the `Build` call on a checkout that has never restored that project - which is every CI run; that the image project reads no such property now; and that the remedy, if one is ever needed again, is to give the `Restore` call a global property the `Build` call does not pass, which makes MSBuild evaluate the project a second time (measured). That remedy was deliberately **not** taken as the fix: it works, but it would leave the notice path still depending on a restore having happened, so any other route into the image project would keep the defect, and the reason for the odd extra property would be invisible at the site.

## Gaps a reviewer should know

- **Final acceptance is CI, not this handoff.** The failure only happens on a checkout that has never restored the image project, and the local verification reached that state by deleting `artifacts/obj/InstallImage` on an otherwise warm tree. Check `gh run list --workflow=Installer --branch modernization` for the run on this commit rather than assuming - and that the whole workflow is green, including the *Check the MSI*, *Installed documentation links* and *Third-party notices* steps that follow the MSI build.
- **CI is on a different runtime-pack patch than this machine** - 10.0.16 against 10.0.8, because `global.json` rolls the SDK forward by feature band. Nothing in the fix names a version (that is the point), but the only run that proves it at 10.0.16 is CI's.
- **The version-mismatch error has never fired on real input**, and cannot be made to today: central package management puts the whole repository on one framework version. If a reviewer judges an unreachable-today error not worth its lines, deleting it leaves the fix intact - it changes no path, it only refuses one.
- **Three packs contribute files, two carry a notice.** `Microsoft.WindowsDesktop.App.Runtime.win-x64` ships only a `LICENSE` (checked on the 10.0.8 packs), and this change does not alter that: the selection by `RuntimePackName` simply ignores it. A future pack that grows a notice file is caught by the unexpected/missing-pack errors, not by anything new here.
- `ResolveFrameworkReferences` is the SDK's own target, so nothing was added to `Directory.Build.targets` and no project but the image project is affected. Its returned metadata was measured across projects through the `MSBuild` task (the way the fix calls it), not read from documentation.
