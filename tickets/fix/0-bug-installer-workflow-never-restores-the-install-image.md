description: The Installer workflow (.github/workflows/installer.yml) has failed on every run since it was added - 39 runs, ae8674a7 (installer-msi) through b1c193ab - because the MSI build cannot find the install image's restore output; no CI run has ever built or checked the MSI.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: .github/workflows/installer.yml, installer/msi/Dataphor.Installer.wixproj, installer/image/InstallImage.csproj
----
# Fix: the Installer workflow never restores the install image

Filed by the gardener, 2026-12-07. `build.yml` is green at b1c193ab; this is the *other* workflow, which the garden had not been checking.

## The failure

Every run of the `Installer` workflow on `modernization` has failed, first at ae8674a7 (`ticket(review): installer-msi`, the commit that added the workflow), last at b1c193ab (run 46868500707). No run has ever succeeded, so the range is the workflow's whole life: **ae8674a7..b1c193ab**. Sampled runs (46731607755, the first; 46746788560; 46846002119; 46868500707, the latest) all fail identically, in the step **Build the MSI** (`dotnet build installer/msi/Dataphor.Installer.wixproj -c Release -p:DataphorBuildNumber=...`), after the solution build step has succeeded:

```
error NETSDK1004: Assets file 'D:\a\Dataphor\Dataphor\artifacts\obj\InstallImage\project.assets.json' not found. Run a NuGet package restore to generate this file. [D:\a\Dataphor\Dataphor\installer\image\InstallImage.csproj]
```

So the steps after it - `InstallerPackageTest` against the built package, and the installed-documentation link check - have never run in CI either.

## Likely cause (a guess - verify it before fixing)

`InstallImage.csproj` is deliberately not in `Dataphor.slnx`, so the solution build does not restore it. The workflow's comment says the wixproj "builds the image itself, so the second command alone would also work from a clean checkout - it would just do the restore inside the publish". The CI log says it does not: the restore that `dotnet build` of the wixproj performs evidently does not reach `InstallImage.csproj`, which the wixproj reaches through a project reference (or an MSBuild task call) its restore graph does not follow. A local checkout that ever ran `dotnet build installer/image/InstallImage.csproj` already has `artifacts/obj/InstallImage/project.assets.json`, which would hide this on the machine `installer-msi` was verified on.

## What to do

1. Reproduce it from a **clean clone** (or after deleting `artifacts/`): `dotnet build Dataphor.slnx -c Release`, then `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release`. It should fail with NETSDK1004. If it does not, compare against the CI runner's SDK (10.0.404 in the log) before going further.
2. Fix it where it belongs - the wixproj/image project, so that the one-command claim in AGENTS.md (**The installer**) is true from a clean checkout - rather than only by adding a restore step to the workflow. If the fix ends up in the workflow, correct the workflow comment and AGENTS.md so neither claims what is not so.
3. Prove it from a clean state locally with the two commands above, then push and confirm the `Installer` run is green: `gh run list --branch modernization --workflow installer.yml --limit 1`. The later steps (`InstallerPackageTest` with `DATAPHOR_TEST_MSI`, the installed-docs link check) are running in CI for the first time, so they may fail on their own; treat a failure there as part of this ticket.
