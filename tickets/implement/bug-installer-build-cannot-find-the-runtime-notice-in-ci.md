description: The installer build looks for the .NET runtime's licence notice in a folder it works out from a setting that is empty on a fresh machine, so the build stops instead of finding the file. Ask the build tools where they actually put the runtime instead.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, installer/msi/Dataphor.Installer.wixproj
repro: verified
difficulty: medium
----
## What fails

The **Installer** workflow has failed on every push from `c30f3cf6` (`ticket(implement): debt-third-party-notices-file`, 2026-12-12) onwards - eleven runs at the time of writing, the last green one `9533dc93` (run 49011749842). Step *Build the MSI*:

```
installer\image\InstallImage.csproj(343,5): error : The .NET runtime's own third-party notice is not at
'Microsoft.NETCore.App.Runtime.win-x64\10.0.16\THIRD-PARTY-NOTICES.TXT'. The product installs that runtime, ...
```

The path in that message has no folder in front of it, which is the whole story: it was built as `$(NuGetPackageRoot)%(Identity)\THIRD-PARTY-NOTICES.TXT` and `$(NuGetPackageRoot)` was empty. The ASP.NET Core notice on the next line is built the same way and fails the same way as soon as the first one is fixed.

## Reproduced

Verified locally on 2026-12-12, producing the identical error (with this machine's runtime-pack version, 10.0.8, in place of CI's 10.0.16).

The condition to recreate is a checkout where `installer/image/InstallImage.csproj` has not been restored yet - which is every CI run, because `artifacts/` is not cached - reached through the nested shape the MSI build uses. `installer/msi/Dataphor.Installer.wixproj`'s `DataphorBuildInstallImage` target calls the image project twice with the `MSBuild` task, once for `Restore` and once for `Build`. Both calls pass the same global properties, so MSBuild evaluates the image project **once**, for the `Restore` call - before the restore has written `artifacts/obj/InstallImage/InstallImage.csproj.nuget.g.props`, which is the file that defines `NuGetPackageRoot`. The `Build` call then reuses that evaluation and sees the property empty. On a machine that has built the image before, the file is already there from the previous run and the property is set, which is why the implementing ticket's local MSI build passed.

Delete the restore outputs and drive the image project through that same nested shape - this skips the WiX and installer-validation time and still reproduces:

```
rm -rf artifacts/obj/InstallImage
dotnet msbuild <harness>.proj -v:m
```

where `<harness>.proj` (write it outside the repository) is:

```xml
<Project DefaultTargets="Go">
  <Target Name="Go">
    <MSBuild Projects="C:\...\installer\image\InstallImage.csproj" Targets="Restore" Properties="Configuration=Release" />
    <MSBuild Projects="C:\...\installer\image\InstallImage.csproj" Targets="Build" Properties="Configuration=Release" />
  </Target>
</Project>
```

The staleness itself was reproduced separately, down to one property, with a throwaway project whose only target prints `$(NuGetPackageRoot)`: driven through that same two-call harness it printed empty on the first run and the real path on the second (once an `obj` folder existed). Giving the `Restore` call one extra global property that the `Build` call does not pass makes MSBuild evaluate the project twice, and the property is then set on the first run - so the staleness is avoidable, but see *What not to do* below.

## Root cause and the one site to change

`installer/image/InstallImage.csproj`, the `PropertyGroup` that builds `_DataphorImageDotnetRuntimeNoticesSource` and `_DataphorImageAspNetRuntimeNoticesSource` (around lines 332-345). It finds the runtime packs' notice files by **assembling a path**: the NuGet packages folder, from `$(NuGetPackageRoot)`, plus the pack's id and version. Neither half is sound. The property is only defined by a file that a restore writes, so it is empty whenever the project is evaluated before its own restore is visible; and the comment above the checks already records unease about the other half ("it is a derived path, and a future SDK resolving a pack somewhere else would leave the product installing a runtime with no notice for it").

Nothing else in the repository reads `$(NuGetPackageRoot)` - checked across every tracked `.props`, `.targets`, `.csproj` and `.wixproj`; the only other hits are inside generated `*.nuget.g.props` files under `artifacts/`.

## The fix: ask the SDK where the pack is

The .NET SDK resolves each shared framework to a concrete folder and will say which, so there is nothing to derive. Its standard `ResolveFrameworkReferences` target returns one item per framework reference, and each item carries `RuntimePackName`, `RuntimePackVersion` and **`RuntimePackPath`** - an absolute path to the pack root, which is where `THIRD-PARTY-NOTICES.TXT` sits. Measured against `src/hosts/D4Runner/D4Runner.csproj` with the image's publish properties, called across projects through the `MSBuild` task exactly as the fix would (so the metadata is known to survive the return):

```
FWREF Microsoft.NETCore.App    runtimePackName=[Microsoft.NETCore.App.Runtime.win-x64]    runtimePackPath=[C:\Users\<user>\.nuget\packages\microsoft.netcore.app.runtime.win-x64\10.0.8]    ver=[10.0.8]
FWREF Microsoft.AspNetCore.App runtimePackName=[Microsoft.AspNetCore.App.Runtime.win-x64] runtimePackPath=[C:\Users\<user>\.nuget\packages\microsoft.aspnetcore.app.runtime.win-x64\10.0.8] ver=[10.0.8]
```

This needs no new target anywhere - `ResolveFrameworkReferences` is the SDK's own and already declares what it returns - so `Directory.Build.targets` is untouched. In `_DataphorGetImagePrograms`, after the existing call, add a second `MSBuild` task call over the same `@(DataphorImageProgram)` list with `Targets="ResolveFrameworkReferences"` and **the identical `Properties` string** (`$(_DataphorImagePublishProperties);PublishDir=$(_DataphorImageBinDir)`, written as the same expression, not retyped). Identical global properties are what makes the two calls share one project instance, so the second call finds everything the first already built and only has to hand back items; a `Properties` string that differs by even one character builds all seven programs a second time. Measure the image build's wall clock before and after and say what it cost.

Then in `_DataphorComputeImage`, select the returned items by `RuntimePackName` - the same pack ids the `DataphorImageRuntimePack` list already names - and build each notice path from `%(RuntimePackPath)`. Beware one MSBuild trap: a transform in `Include` together with a `%(...)` condition on the source item batches the whole `ItemGroup`, and `->Distinct()` on top of that does not do what it looks like. Select into an intermediate item list first, then transform and `Distinct()` it. There is one returned item per framework reference per program, so the same pack arrives up to seven times and the duplicates must collapse.

What to keep exactly as it is: the two `Exists()` errors, which did their job and are the loud guard if this ever stops holding; and the rule that decides **which** packs must have a notice - `_DataphorImageRuntimePackFile` and the unexpected/missing pack errors built from the files that actually reached `bin\`. `RuntimePackPath` answers only *where* a pack is, never *whether* its files ship. Keep them separate: the framework references a program resolves are not the same set as the packs that contributed files (D4Runner resolves the Windows Desktop framework through a referenced project and publishes none of its files; measured 2026-12-12 - its publish carries files from two packs, 187 and 140, while `ResolvedRuntimePack` for it lists three).

Worth adding while in there, and the natural use of `%(RuntimePackVersion)`: check that the pack version the SDK resolved equals the version the published files came from (the existing `_DataphorImage*RuntimePackFolder` items are `<id>\<version>` built from those files). Central package management makes a mismatch impossible today, but a mismatch is exactly the silent failure that would install the wrong runtime's notice. Make it a loud `Error` naming both versions, or leave it out - do not make it change which path is chosen.

The comment block above the two `Exists()` errors is **about the derivation being removed** and must be rewritten rather than left in place. Say what the new source is and why it needs no `$(NuGetPackageRoot)`; keep the point that the path is checked rather than assumed.

### What not to do

Do not fix this by making the wixproj's `Restore` call carry a distinguishing global property. It works - measured - but it leaves the notice path still depending on a restore having happened, so a developer building the image project through any other route keeps the defect, and the reason for the odd extra property would be invisible at the site. Record it as a tripwire instead:

- A `NOTE:` comment at `DataphorBuildInstallImage` in `installer/msi/Dataphor.Installer.wixproj`, saying that the two `MSBuild` calls share one evaluation of the image project, so any property that the restore writes - anything from `InstallImage.csproj.nuget.g.props`, `NuGetPackageRoot` included - is empty during the `Build` call on a checkout that has never restored that project, which is every CI run; that nothing in the image project reads such a property once this ticket lands; and that the remedy, if one is ever added, is to pass the `Restore` call a global property the `Build` call does not pass, which makes MSBuild evaluate the project a second time.

Do not change `.github/workflows/installer.yml`; nothing is wrong with it. Do not pin a runtime-pack version anywhere - CI's `global.json` rolls the SDK forward by feature band, so CI is on a different patch of the runtime packs than a developer machine (10.0.16 against 10.0.8 as of 2026-12-12) and will move again.

## Tests

No new automated test, and the project's "a bug fix owes its reproduction" rule is met by a build procedure rather than a fixture. The reproduction needs the image project evaluated with no restore outputs *and* the published file list in hand, and that list is a self-contained publish of seven programs - several minutes - so there is no cheap layer underneath it to test at. The guard that catches this class already exists and already fired: the two `Exists()` errors, plus `DataphorCheckInstallImage`'s check that all three notice files reached the image. What was missing was a build from a never-restored checkout, and the Installer workflow is exactly that on every push. So the regression net is CI, and the acceptance for this ticket is CI going green.

No migration-notes entry: this is build plumbing. No installed file changes name or content, no public type or member, no D4 surface, no file format, no error code, nothing an application, a deployment script or a C# extension could notice.

## TODO

- Reproduce first, so the fix is known to address what CI hits: `rm -rf artifacts/obj/InstallImage`, then drive `installer/image/InstallImage.csproj` through the two-call harness above and confirm the same error on the `.NET runtime's own third-party notice` line.
- Add the second `MSBuild` task call to `_DataphorGetImagePrograms`, `Targets="ResolveFrameworkReferences"`, with the identical `Properties` expression as the existing call, collecting `TargetOutputs` into an item list of its own.
- Build both notice source properties in `_DataphorComputeImage` from `%(RuntimePackPath)`, selected by `RuntimePackName`, with duplicates across the seven programs collapsed. Leave the `Exists()` errors and the contributed-files pack rule untouched.
- Optionally add a loud error if the SDK-resolved pack version differs from the version the published files came from.
- Rewrite the comment block above the two `Exists()` errors - the derivation it describes is gone.
- Add the `NOTE:` tripwire at `DataphorBuildInstallImage` in `installer/msi/Dataphor.Installer.wixproj` about the shared evaluation.
- Verify from the reproduction state: `rm -rf artifacts/obj/InstallImage`, then the two-call harness must build the image with no error, and `artifacts/image/release/` must hold `THIRD-PARTY-NOTICES.txt`, `THIRD-PARTY-NOTICES-dotnet-runtime.txt` and `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt`, the last two being the runtime packs' files (check the first line of each).
- Verify the real path once: `dotnet build Dataphor.slnx -c Release`, then `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release`, from a state with `artifacts/obj/InstallImage` deleted - the same two commands the workflow runs. Report the wall clock of the image build and whether the second `MSBuild` call cost anything measurable.
- Delete the harness file afterwards; write it outside the repository so there is nothing to leave behind.
- Say in the handoff that final acceptance is the Installer workflow going green, including the `InstallerPackageTest` and installed-documentation-link steps that run after the MSI build, and that the reviewer should check `gh run list --workflow=Installer --branch modernization` rather than assume it.
