description: Building the installer from a fresh copy of the repository used to fail, because one of the projects the installer build pulls in was never prepared for building first. It now prepares it, so the automated installer build can get past the step that has failed every time since it was added.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/msi/Dataphor.Installer.wixproj, .github/workflows/installer.yml
repro: verified
difficulty: easy
----
# Review: the installer build now restores the install-image project before building it

## What changed

Two files, comments aside a three-line change.

- `installer/msi/Dataphor.Installer.wixproj`, target `DataphorBuildInstallImage`: a second `MSBuild` task call, asking the image project for its `Restore` target, immediately before the existing call that asks for `Build`. An MSBuild task call builds a project but does not restore it, and the image project is in neither restore graph `dotnet build` walks (it is deliberately absent from `Dataphor.slnx` and deliberately not a `ProjectReference` here), so nothing restored it and the .NET SDK failed its build with `NETSDK1004` on the missing `project.assets.json`. The target's leading comment grew two paragraphs saying that, why restore must be its own task call, that the restore walks the image's whole reference graph and so is a third of a second on an already-restored checkout, and that `dotnet build --no-restore` on the wixproj does not suppress it.
- `.github/workflows/installer.yml`: the comment above the two build steps. It used to assert that the second command alone "would also work from a clean checkout" - the belief that produced this bug. It now says that is true because the wixproj restores the image itself, names the `NETSDK1004` failure as the reason no run got past that step, and gives the real reason the solution is built first: the `Check the MSI` step runs with `--no-build` and needs the test assembly to exist.

The ticket's two rejected fixes stand as rejected: no restore step was added to the workflow (that would leave the one-command claim in `AGENTS.md` and the wixproj's header false), and the image was not made a `ProjectReference` (that would undo the design the target's own comment records and start feeding the wixproj's global properties into the image's carefully chosen publish property set).

One deviation from the ticket, found while validating: the first draft of the wixproj comment wrote the switch literally as `-``-no-restore`, and a double dash inside an XML comment is illegal - MSBuild refused to load the project with `MSB4025` before it even started. The comment now names it as "the `no-restore` switch". **Worth a glance from review:** this is the kind of thing a prose edit to any `.wxs`/`.csproj`/`.wixproj` comment in this repository can hit, and nothing warns about it in advance except a failed build.

## How it was validated

From a clean image state, as the ticket prescribes - `artifacts/obj/InstallImage/` deleted first, so the exact precondition the defect needs was present:

- `dotnet build Dataphor.slnx -c Release` - 0 errors, 43 s.
- `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release` - 0 errors, 2 m 36 s, reaching `Dataphor.Installer -> artifacts\installer\release\Dataphor.msi`. No `NETSDK1004`. Before the patch this same command fails in about two seconds; it was observed failing that way in the `fix` stage.
- `dotnet test tests/DAE.Server.Tests -c Release --no-build --filter InstallerPackageTest` with `DATAPHOR_TEST_MSI` set to the forward-slash absolute path of that package (the shape `${{ github.workspace }}` produces) - 8 of 8 passed, including `ThePackageInstallsTheInstallImage`, which extracts the package.
- The installed-documentation link check as the workflow runs it: `dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir`, then `tools/docs-link-check/check_links.py` over that folder's `docs` - `494 files scanned, 3662 links checked, 0 errors, 0 pending, 17 external`.

Filters used: `--filter InstallerPackageTest` on `tests/DAE.Server.Tests`, and nothing else. This change touches no engine code and no test infrastructure, so per the project's per-stage testing rule there is nothing wider that a regression could hide in - the only runtime behaviour altered is which MSBuild targets run inside one installer target.

## On tests

**No new automated test, deliberately** - this is the one thing in the handoff worth weighing rather than accepting. The reproduction of the bug is "build the installer in a checkout that has never built the image", and the thing that performs it on every push is the `Installer` workflow itself, running on a runner that starts from a clean clone. A unit test cannot stand in for that without deleting shared build output and then sitting through a multi-minute image build, and a test that reads the wixproj's XML looking for the word `Restore` would check the wiring rather than the behaviour - which the project's testing rule excludes. The project's rule asks a bug fix for its reproduction; here the reproduction already exists in CI, and the gap was that nobody read the result, which the gardener now does. If review disagrees, the cheapest honest test is a fixture that runs `dotnet msbuild installer/image/InstallImage.csproj -t:ResolvePackageAssets` with a temporary `BaseIntermediateOutputPath`, which skips the image build entirely; it was not written because it asserts on restore, not on the installer.

**No migration-notes entry.** Nothing an application, a deployment script or a C# extension can observe changes shape: a documented command that did not work now works. The only visible difference in output is one extra `Restored ...InstallImage.csproj` line.

## Still outstanding, and it belongs to whoever sees the push land

**CI has not confirmed this.** The commit for this ticket is pushed after the stage ends, so this run cannot observe its own result. Check it with:

    gh run list --branch modernization --workflow installer.yml --limit 1

Two things to know when reading that run:

- The two steps after the previously failing one - `Check the MSI` and `Installed documentation links` - will be running in CI for the **first time ever**. Both were exercised by hand on this machine and both pass, but that proof is local. A failure in either is part of this ticket's subject, not a new defect to file elsewhere.
- **Watch the job's resource use.** No run has ever got past the fourth step, so nothing is known about this job's disk or time footprint on `windows-latest`. The image build publishes seven programs self-contained for `win-x64` on top of a full framework-dependent Release solution build, which is a second set of intermediate output for those projects. Locally the image is around 231 MB and the wixproj step took 2 m 36 s on an already-built solution. The job timeout is 60 minutes, which is generous; disk is the untested one.
