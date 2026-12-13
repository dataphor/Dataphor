description: The installer has not built in CI since the product started shipping the .NET runtime's third-party notices: the install image looks for the runtime's notice file under a package folder that is blank on a fresh CI machine, so it looks in the wrong place and stops the build.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, .github/workflows/installer.yml
----
## What fails

The **Installer** workflow (`.github/workflows/installer.yml`) has failed on every push from `c30f3cf6` (`ticket(implement): debt-third-party-notices-file`, 2026-12-12) through at least `2338303e` - ten runs in a row; the last green run is `9533dc93` (run 49011749842). The Build and Docs workflows stayed green, so nothing else flagged it. Step *Build the MSI*, run 49040762035:

```
installer\image\InstallImage.csproj(343,5): error : The .NET runtime's own third-party notice is not at
'Microsoft.NETCore.App.Runtime.win-x64\10.0.16\THIRD-PARTY-NOTICES.TXT'. The product installs that runtime, ...
```

## Diagnosis (from the message and a local evaluation; not yet confirmed on a runner)

The path in the message is relative: it starts with the package id, not with a folder. `_DataphorImageDotnetRuntimeNoticesSource` is built as `$(NuGetPackageRoot)%(Identity)\THIRD-PARTY-NOTICES.TXT`, so on the runner **`$(NuGetPackageRoot)` evaluated empty** when that target ran. The ASP.NET Core notice is built the same way and would fail the same way next.

Locally it is set - `dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:NuGetPackageRoot` gives `C:\Users\<user>\.nuget\packages\` - because `NuGetPackageRoot` is defined by the project's own `artifacts/obj/InstallImage/InstallImage.csproj.nuget.g.props`, which an earlier restore on this machine wrote. A fresh CI checkout has no such file when the install image project is first evaluated inside the wixproj build, so the property is blank there even though the publish itself succeeds. That is why the implementing ticket's local MSI build passed. (`AGENTS.md` mentions an earlier defect of the same family, `bug-installer-workflow-never-restores-the-install-image`.)

## Expected fix

Find the notice without depending on `$(NuGetPackageRoot)` being set at evaluation time. The most robust source is the runtime-pack files the publish already resolved: `_DataphorImageRuntimePackFile` items carry `NuGetPackageId`/`NuGetPackageVersion`, and their full paths are inside the pack, so the pack's root (and its `THIRD-PARTY-NOTICES.TXT`) can be derived from where those files actually came from - which also survives a future SDK resolving packs from `dotnet\packs`. Keep the existing `Exists()` errors; they did their job.

Reproduce the CI condition locally before and after: delete `artifacts/obj/InstallImage/` (and the image's other restore outputs if needed) and run `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release` from that state, the way the workflow does after `dotnet build Dataphor.slnx -c Release`. Confirm the fix on CI: the Installer workflow must go green, including `InstallerPackageTest` and the installed-docs link check that run after the MSI build.
