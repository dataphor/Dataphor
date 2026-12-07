description: Building the installer from a fresh copy of the repository fails, because one of the projects the installer build pulls in along the way is never prepared for building first. Every automated installer build has failed this way since the automation was added, so the installer has never been checked by CI.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/msi/Dataphor.Installer.wixproj, .github/workflows/installer.yml, installer/image/InstallImage.csproj
repro: verified
difficulty: easy
----
# Implement: restore the install-image project before the installer build uses it

Reproduced, diagnosed and the correction verified in the `fix` stage on 2026-12-07, SDK 10.0.204 (CI uses 10.0.404; the behaviour is not version-specific - it follows from how MSBuild and NuGet divide work).

## What is wrong

`installer/msi/Dataphor.Installer.wixproj` builds the install-image project for itself, in its `DataphorBuildInstallImage` target, with an MSBuild task call:

```xml
<MSBuild Projects="$(MSBuildThisFileDirectory)..\image\InstallImage.csproj"
         Targets="Build"
         Properties="Configuration=$(Configuration)" />
```

An MSBuild task call builds a project; it does **not** restore it. The restore `dotnet build` runs for you covers the project named on the command line and the projects it reaches through `ProjectReference`, and `InstallImage.csproj` is reached through neither - it is deliberately not in `Dataphor.slnx` (so the solution build does not restore it either) and deliberately not a `ProjectReference` of the wixproj (the target's own comment says why). Nothing restores it, so the .NET SDK fails its build on the missing restore output:

```
error NETSDK1004: Assets file '...\artifacts\obj\InstallImage\project.assets.json' not found.
Run a NuGet package restore to generate this file. [...\installer\image\InstallImage.csproj]
```

That is every `Installer` workflow run on `modernization`, ae8674a7 through b1c193ab - 39 runs, none green, the workflow's whole life. The step after the solution build is the one that fails, so `InstallerPackageTest` against a CI-built package and the installed-documentation link check have never run in CI at all.

**Why nobody saw it locally.** The file the error names is build output that, once written, stays written. Any checkout where `dotnet build installer/image/InstallImage.csproj` has ever run - which is the documented way to build the image, and what the installer work was done against - already has it, and from then on the wixproj builds fine. A fresh clone, a CI runner, or a `artifacts/obj/InstallImage/` that has been cleaned does not.

Reproduced on this machine by moving `artifacts/obj/InstallImage/` aside and running the second of the two documented commands; it fails in about two seconds with exactly the CI error. The same error, from the same cause, also comes out of the cheaper probe `dotnet msbuild installer/image/InstallImage.csproj -t:ResolvePackageAssets -p:Configuration=Release`, which is useful while iterating because it skips the image build entirely.

## The correction, verified

Restore the image project in the same target, through its own MSBuild task call, immediately before the build call. Three added lines:

```xml
  <Target Name="DataphorBuildInstallImage" BeforeTargets="CoreCompile">
    <MSBuild Projects="$(MSBuildThisFileDirectory)..\image\InstallImage.csproj"
             Targets="Restore"
             Properties="Configuration=$(Configuration)" />
    <MSBuild Projects="$(MSBuildThisFileDirectory)..\image\InstallImage.csproj"
             Targets="Build"
             Properties="Configuration=$(Configuration)" />
  </Target>
```

Measured with that patch applied and `artifacts/obj/InstallImage/` deleted first:

- `dotnet msbuild installer/msi/Dataphor.Installer.wixproj -t:DataphorBuildInstallImage -p:Configuration=Release` - exit 0, no errors, `Restored ...InstallImage.csproj (in 334 ms)` and `41 of 42 projects are up-to-date for restore`, then the whole image built and its own checks (the layout-superset check, the five named files, the four `bin\DAEService.*` files) passed.
- The restore reaches the image project's whole graph, not just the project file named: the image references `tools/layout/Layout.csproj`, which references everything that ships. That is why the cost is a third of a second on a machine whose packages are already restored, which on CI they are - the solution build runs first and the NuGet cache is keyed and restored in the job.

**It must be a separate MSBuild task call, and `Restore` must not be asked for in the same call as `Build`.** NuGet's restore and a build need different project evaluations (restore deliberately skips the package imports the build needs), which is why `dotnet build` runs restore as its own pass. Two calls is the same arrangement, inside the target.

A variant that additionally passes `MSBuildRestoreSessionId=$([System.Guid]::NewGuid())` to the restore call - mirroring what MSBuild's own `-restore` switch does to keep the restore evaluation out of the build's evaluation cache - was tested and also works. **Do not add it**: in this project the plain form is provably enough, because the build call is the first time anything evaluates `InstallImage.csproj` with that set of global properties, so there is no earlier cached evaluation for it to pick up. An unexplained GUID property would only invite the next reader to wonder.

### Two fixes deliberately not taken

- **A restore step in the workflow.** It would turn CI green and leave the one-command claim in `AGENTS.md` (**The installer**) and in the wixproj's own header comment false for everyone building from a clean clone. The defect is in the project, so the fix is in the project.
- **Making the image a `ProjectReference` of the wixproj.** It would carry restore along the reference graph, but it undoes the design the target's comment records, and it would start passing the wixproj's `Platform` and the rest of its global properties into the image build, which currently receives `Configuration` and nothing else. The image's seven programs are built with a carefully chosen property set (`RuntimeIdentifier`, `SelfContained`, `SatelliteResourceLanguages`, `PublishDir`); feeding a different outer property set into that is a change worth its own ticket, not a side effect of a restore fix.

## What else the stage found

The two workflow steps after the failing one have never run in CI. Both were exercised by hand on this machine and both pass, so there is no second defect waiting - but the proof is local, so re-run them (below) after a fresh build rather than taking it on trust.

- **Check the MSI.** `DATAPHOR_TEST_MSI` set to the forward-slash path the workflow's `${{ github.workspace }}` expression produces, against the local Release package: 8 of 8 passed, extraction included. (The fixture calls `Path.GetFullPath` on the variable for exactly this reason, and its comment says so.)
- **Installed documentation links.** `dotnet msbuild ... -getProperty:DataphorImageDir` works with no restore - property evaluation needs none - and the checker reported `494 files scanned, 3662 links checked, 0 errors, 0 pending, 17 external` against a freshly built Release image (1,595 files).

**Watch the job's resource use the first time it completes**, since no run has ever got past the fourth step: the image build publishes seven programs self-contained for `win-x64` on top of a full framework-dependent Release solution build, which is a second set of intermediate output for those projects. The step budget is a 60-minute job timeout, which is generous, but disk on `windows-latest` has never been tested against this job.

## On tests, and on migration notes

**No new automated test.** The reproduction of this bug is "build the installer in a checkout that has never built the image", and the thing that performs that reproduction on every push is the `Installer` workflow itself, on a runner that starts from a clean clone - which is precisely the state the defect needs and the state a developer's machine almost never returns to. A unit test cannot stand in for it without deleting shared build output and running a multi-minute image build, and a test that reads the wixproj's XML looking for the word `Restore` would check the wiring rather than the behaviour. The project's testing rule asks a bug fix for its reproduction; here the reproduction already exists in CI and the gap was that nobody read the result, which the gardener now does. Say this in the handoff so review can weigh it rather than discover it.

**No migration-notes entry.** Nothing an application, a deployment script or a C# extension can observe changes shape: a command that was documented to work and did not now works. The only visible difference is one extra `Restored ...` line in the build output.

## TODO

- Apply the three-line patch above to `DataphorBuildInstallImage` in `installer/msi/Dataphor.Installer.wixproj`. That file is indented with **two spaces** (not tabs, unlike most of the tree), CRLF, no byte-order mark - preserve all three.
- Extend that target's comment to say why the restore call is there: an MSBuild task call builds but does not restore, the image project is in neither restore graph (not in the solution, not a `ProjectReference` - the two facts the surrounding comments already explain), and restore has to be its own task call. Mention that the restore walks the image's reference graph, so it is a no-op on a checkout that is already restored. Worth a sentence too that `--no-restore` on the wixproj does not suppress this inner restore; it is a third of a second and nothing reads a property that would let it.
- Correct the comment in `.github/workflows/installer.yml` above the two build steps. It currently says the second command alone "would also work from a clean checkout - it would just do the restore inside the publish", which is the belief that produced this bug. It now works because the wixproj restores the image project itself; say that, and keep the real reason the solution is built first (it is the build the `Check the MSI` step then uses with `--no-build`).
- Prove it from a clean state locally, in this order: delete `artifacts/obj/InstallImage/`, then `dotnet build Dataphor.slnx -c Release`, then `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release`. The second command must reach a built MSI with no `NETSDK1004`. Keep the output streaming to the runner; do not redirect it.
- Run the targeted tests for the area, and name the filters used in the handoff: `dotnet test tests/DAE.Server.Tests -c Release --no-build --filter InstallerPackageTest` with `DATAPHOR_TEST_MSI` pointing at the package the previous step just built, and the installed-documentation link check as the workflow runs it (`dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir`, then `tools/docs-link-check/check_links.py` over that folder's `docs`). Nothing else: this change touches no engine code.
- In the handoff, record that CI confirmation is still outstanding and belongs to whoever sees the push land - the commit for this ticket is pushed after the stage ends, so this run cannot observe its own result. The check is `gh run list --branch modernization --workflow installer.yml --limit 1`, and a failure in the two later steps, which will be running in CI for the first time, is part of this ticket's subject rather than a new one.
