description: Replace the fifteen-year-old installer with a new one that installs, upgrades and uninstalls cleanly, leaves an older Dataphor installation and all customer data alone, and is built by the ordinary build instead of a copy of an old tool kept in the repository.
prereq: installer-publish-profiles
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/msi/Dataphor.Installer.wixproj, installer/msi/Package.wxs, installer/msi/Files.wxs, Directory.Packages.props, .github/workflows/build.yml, Setup/, Utilities/Wix/, docs/migration-notes/deployment-and-hosting.md, docs/architecture/on-disk.md, docs/modernization-plan.md, docs/modernization-plan/known-defects.md, AGENTS.md
difficulty: hard
----
# The MSI

Closes K16. The old installer is `Setup/`: WiX 3.5 driven by a 60 MB copy of the toolset checked into `Utilities/Wix`, a hard-coded version `3.1.5779`, no upgrade logic at all (a new MSI installs beside the old one), a hand-written MSBuild task (`Setup/Dataphor.Build/SyncWiXFiles.cs`) that regenerates every component GUID on every build and puts many files in one component, a `WixUILicenseRtf=license.rtf` naming a file that does not exist, a placeholder registry key copied from a tutorial (`HKCU\Software\Microsoft\MyApplicationName`), shortcuts whose `WorkingDirectory` names a directory id (`APPLICATIONROOTDIRECTORY`) that is defined nowhere, 32-bit Program Files, no service registration, and features for two web applications that no longer exist. Its file list names six third-party assemblies that are gone from the tree. None of it is worth repairing.

This item builds the replacement and deletes both trees. Service registration, firewall rules and the event-log source are **not** here: they are `installer-service-and-firewall`, immediately after, so that this ticket is one coherent change - a package that installs files, shortcuts and features - and the machine-state work is its own.

## The toolset: WiX 5.0.2

Q11 of the plan asked whether the "Open Source Maintenance Fee" that current WiX releases carry for commercial use is acceptable, and answered: pin the newest major version that does not carry it, because Dataphor is open source and commercial use is downstream. **That version is 5**, and the newest 5.x on nuget.org is `5.0.2` (`dotnet package search WixToolset.Sdk --exact-match`, 2026-12-01, which lists 4.0.5, 4.0.6, 5.0.0-5.0.2, 6.0.0-6.0.2, 7.0.0, 7.0.1 - the fee arrives with 6). Confirm that from WiX's own release notes and licence text before writing the pin, and record the version, the reason and the date in a comment beside it. The three extensions needed are published at the same version: `WixToolset.Util.wixext`, `WixToolset.UI.wixext`, `WixToolset.Firewall.wixext` (all 5.0.0-5.0.2 available).

If WiX 5 turns out not to work under the .NET 10 SDK, **do not quietly move to 6** - that accepts a fee this project decided against. Route the question to `blocked/` with the alternatives.

It does work. Measured 2026-12-01 on .NET SDK 10.0.204 with no Visual Studio involvement: a probe `Dataphor.Installer.wixproj` with `Sdk="WixToolset.Sdk/5.0.2"`, `OutputType=Package`, `InstallerPlatform=x64`, a `Package` element with `Scope="perMachine"`, `MajorUpgrade`, `MediaTemplate EmbedCab="yes" CompressionLevel="high"` and a `Files Include="...**"` harvest built a working x64 MSI in about 6 seconds with 0 warnings, and `msiexec /a <msi> /qn TARGETDIR=<folder>` extracted the expected tree **unelevated**.

### Two integration facts, measured

**The repository's root `Directory.Build.props` applies to the wixproj, and one property in it breaks the build.** `EnableDefaultItems=false` - set deliberately, because every project in this repository lists its own items - also suppresses WiX's own glob of `*.wxs`, so nothing compiles and the build fails with a thoroughly misleading `MSB3030: Could not copy the file "obj\Release\Probe.msi" because it was not found`. Measured one property at a time: `TargetFramework`, `SignAssembly` and `UseArtifactsOutput` are all harmless (the wixproj ignores the artifacts output path and writes to its own `bin\`, which `.gitignore` already covers). **The fix is to list the `.wxs` files explicitly** - `<Compile Include="Package.wxs" />` - which is this repository's convention anyway and was verified to build clean. Do **not** insulate the folder with a stub `Directory.Build.props`: that also works, and it costs the installer the repository's version properties and central package management for no gain.

**Central package management applies too.** A `PackageReference` with a `Version` attribute fails restore with `NU1008`. The extension versions go in `Directory.Packages.props` as `PackageVersion` entries, with the Q11 note beside them, and the `.wixproj` references them without a version. The WiX **SDK** version in the `Sdk` attribute is not a `PackageReference` and is pinned inline.

Set `OutputPath` to `$(ArtifactsPath)installer\$(Configuration.ToLowerInvariant())\` so the MSI lands with the rest of the build output (verified to work). `EmbedCab="yes"` keeps the cabinet inside the MSI; without it a loose `cab1.cab` is written beside it.

## The package

| | |
|---|---|
| Name | Dataphor |
| Manufacturer | Alphora |
| Version | `$(VersionPrefix).$(DataphorBuildNumber)` from the root `Directory.Build.props`, passed to the `.wxs` as a preprocessor define |
| UpgradeCode | `B08DF609-D4F8-48CF-9620-A7F65D080EAB`, unchanged from 3.1 |
| Scope | perMachine |
| Platform | x64 |
| Install folder | `%ProgramFiles%\Alphora\Dataphor 4\`, with `bin\`, `Libraries\` and `docs\` beneath it |
| Source | the install image, `$(DataphorImageDir)`, from `installer-publish-profiles` |

The install folder carries the major version because a 3.x installation stays where it is and a 5.x one will want the same courtesy; `Alphora\` groups it the way `%ProgramData%\Alphora\Dataphor\4\` already does. `bin\` keeps the image's own folder name, so the installed tree and the build's image are the same shape and the one can be tested as the other. (The binaries' folder may be named anything: `PathUtility.GetInstallationDirectory` pops exactly one level now, whatever the folder is called. It used to pop two when the folder was named `bin`, which is why the name matters enough to say.)

### Upgrades, and the 3.x installation that must survive

This is the one place where two of the plan's target bullets pull against each other, and getting it wrong silently uninstalls a customer's working 3.1 server.

D10 says `MajorUpgrade` with the existing upgrade code. The target list also says *a 3.x installation is left alone and can remain installed side by side*. A bare `<MajorUpgrade />` element matches **every** product carrying that upgrade code at a lower version - and 3.1's MSI carries this very upgrade code at version `3.1.5779`. So the plain element would remove the 3.1 installation as part of installing 4.0.

The resolution keeps both: the upgrade code stays, and the version range is written out so that it starts at 4.0.0.

```xml
<Upgrade Id="B08DF609-D4F8-48CF-9620-A7F65D080EAB">
  <!-- 4.x only: 3.1's MSI carries this same upgrade code at 3.1.5779 and must not be touched. -->
  <UpgradeVersion Minimum="4.0.0.0" IncludeMinimum="yes"
                  Maximum="$(ProductVersion)" IncludeMaximum="yes"
                  MigrateFeatures="yes" Property="DATAPHOR4FOUND" />
  <UpgradeVersion Minimum="$(ProductVersion)" IncludeMinimum="no"
                  OnlyDetect="yes" Property="DATAPHOR4NEWERFOUND" />
</Upgrade>
```

with `RemoveExistingProducts` scheduled **early**, right after `InstallValidate`, and a launch condition on `DATAPHOR4NEWERFOUND` that refuses a downgrade with a message. Two reasons the removal has to be early rather than late. First, it makes an upgrade a clean remove-then-install, which sidesteps the trap `Directory.Build.props` already records in a `NOTE`: with `DataphorBuildNumber` left at 0 every build produces `FileVersion 4.0.0.0`, and Windows Installer does not replace a file of equal version during a late-scheduled upgrade. Second, it means the old service is stopped and unregistered before the new files arrive, which is what `installer-service-and-firewall` needs.

`IncludeMaximum="yes"` with `MigrateFeatures` makes reinstalling the same version behave as an upgrade rather than as two installed products, which matters while `DataphorBuildNumber` is 0 and every local build is `4.0.0.0`. CI passes `-p:DataphorBuildNumber=${{ github.run_number }}`, so a CI-built MSI has a distinct version.

Prove it rather than reasoning about it: `installer-test` owns the scripted install/upgrade/uninstall run, but this ticket must at least read the `Upgrade` table out of the built MSI and confirm `VersionMin` is `4.0.0.0`, and say so in the handoff.

### Features

| Feature | Contents | Default |
|---|---|---|
| Server | `bin\` and `Libraries\`, the Service Configuration Utility shortcut | installed |
| Dataphoria | the Dataphoria shortcut | installed |
| WindowsClient | the Windows client shortcut | installed |
| Documentation | `docs\` and a Start-menu shortcut to that folder | installed |

`bin\` is not split per program. The seven executables share one self-contained runtime and one set of assemblies, the shared part is the great majority of the 255 MB, and a per-program split would mean working out which framework file belongs to which program - precisely the per-file bookkeeping that makes an installer fragile. So the three program features carry their shortcuts and nothing else, and the files are the Server feature's. Say that in a comment where a reader will look for the missing split.

### What the Documentation feature actually contains (added by the review of `installer-publish-profiles`)

The install image's `docs\` folder is not all of `docs/`: it is the user's guide, the developer's guide, the reference, the shared images, the glossary and the bibliography. The repository's own documents - the architecture pages, the modernization plan, the migration notes, the contributing pages - are deliberately left out, and so is `docs/README.md`, which is the index of *all* of them. The list lives in `installer/image/InstallImage.csproj`, in the two item lists `DataphorImageDocFolder` and `DataphorImageDocFile`, and the reasoning is in the comment above them.

Two things follow for this ticket, measured 2026-12-01 by resolving every relative link in the shipped pages against the shipped set:

- **Ten links in six of the shipped pages point outside it**, so in an installed Dataphor they lead nowhere: five into `docs/architecture/` (from `docs/reference/call-level-interface.md`, `docs/reference/frontend-nodes/README.md` and `docs/reference/libraries/PGSQLDevice.md`), three to the repository's `AGENTS.md` (from `docs/reference/compiler-defines.md` and `docs/reference/error-codes.md`), one to `docs/migration-notes.md` (from `docs/users-guide/frontend-clients.md`) and one to the plan's appendix B (from `docs/reference/compiler-defines.md`). Decide for each whether the sentence should cite the project's web pages by absolute URL instead, or whether the page it points at belongs in the shipped set after all - and then **stop the class coming back**: `tools/docs-link-check/check_links.py` already takes the folder to check as an argument, so running it over the built image's `docs\` folder is the guard, in the installer's CI job beside the MSI build. It cannot be switched on until those ten links are resolved, which is why it is here and not in `installer-publish-profiles`.
- **The installed `docs\` folder has no index page of its own.** The Documentation shortcut opens the folder, and what a reader meets is three guide folders and two loose pages. Either give the feature a short index written for the image - the three guides, the glossary, the bibliography, and nothing that is not installed - or say in a comment at the shortcut that the folder listing is the index on purpose.

### Files

Harvest with WiX 5's own `<Files Include="..." />` element, one `ComponentGroup` per folder of the image:

```xml
<ComponentGroup Id="BinFiles" Directory="BINFOLDER">
  <Files Include="$(ImageDir)bin\**" />
</ComponentGroup>
```

Verified 2026-12-01 to recreate the tree exactly - `bin\a.txt`, `bin\b.dll`, `Libraries\Foo\Foo.d4l` came out of the administrative install at those paths. This is what answers K16's two worst file complaints at once: one component per file, and component identities WiX derives from the directory and the file name rather than regenerating them per build. **Check that**, because it is the whole point: build the MSI twice and compare the `Component` table's `ComponentId` column between the two. If the identities are not stable, nothing else in this ticket matters, and a `Files` element is the wrong mechanism.

Three files the old installer carried must not come back, and the `Files` harvest of the image cannot bring them because nothing writes them any more: `DAEService.InstallLog`, `DAEService.InstallState` and `InstallUtil.InstallLog`. `Setup/Files.wxs` still has a harvested row for the first (`id_Bin_DAEService_InstallLog445977006`). Confirm by searching the built MSI's `File` table that none of the three is in it.

### Shortcuts, registry and the two placeholders

Each shortcut goes **inside the component that holds its target executable**, so its lifetime follows the file and it needs no registry key of its own. `WorkingDirectory="BINFOLDER"`, a real directory id - K16's undefined `APPLICATIONROOTDIRECTORY` was the bug.

| Shortcut | Target |
|---|---|
| Dataphoria | `bin\Dataphoria.exe` |
| Dataphor Windows Client | `bin\WindowsClient.exe` |
| Service Configuration Utility | `bin\DAEConfigUtil.exe` |
| Documentation | the `docs\` folder |

No uninstall shortcut: Windows has one of its own, and the 3.1 package suppressed its Add/Remove entry's Modify button (`ARPNOMODIFY=1`) while offering features, which was self-defeating. Allow modify, and set `ARPPRODUCTICON` from `Dataphor.ico` and `ARPURLINFOABOUT`.

The Start-menu folder is `ProgramMenuFolder\Alphora Dataphor 4`, removed on uninstall by a small component whose key path is **one meaningful registry value** rather than the tutorial placeholder: `HKLM\Software\Alphora\Dataphor\4` `InstallFolder` = `[INSTALLFOLDER]`. That is K16's placeholder-registry-key complaint answered with something a deployment script can actually read, and it is written under `Software\Alphora`, never `Software\Microsoft`.

### Licence and artwork

K16's missing licence file: the MSI's licence page needs RTF, and the repository's `LICENSE` is 26 lines of plain text. Generate `license.rtf` into the intermediate folder from `LICENSE` at build time (a minimal RTF header, the text with `\`, `{` and `}` escaped and one `\par` per line), so the licence shown by the installer cannot drift from the licence in the repository. Point `WixVariable WixUILicenseRtf` at the generated file. If generating it proves awkward, a tracked `installer/msi/license.rtf` is acceptable - but then add a check that its text matches `LICENSE`, because an installer showing a stale licence is worse than an ugly build step.

Carry the three branding files over from `Setup/` with `git mv` and no edits: `Dataphor.ico`, `dataphor-top.bmp` (500x63) and `Dataphor-SideImage.bmp` (501x314), as `WixUIBannerBmp` and `WixUIDialogBmp`. WixUI's nominal sizes are 493x58 and 493x312; the dialog scales the bitmap, so a 1.4% stretch is not worth an image-processing dependency in this build. Say that where the variables are set.

Dialog set: `WixUI_FeatureTree` (welcome, licence, install folder, feature tree, confirm) - the flow 3.1 hand-built out of `WixUI_Common` plus a copied-and-edited `FeaturesDlg`, which the stock dialog set now provides. Drop all of that XML; do not port it.

## Deleting the old trees

In this ticket, with `git rm -r`:

- `Setup/` entirely - `Setup.wxs`, `Files.wxs`, `Files.wxs.bak`, `Clean-Files.wxs`, `Setup.wixproj`, `Setup.sln`, `Setup.target`, `Dataphor.Build/` (the hand-written `SyncWiXFiles` task and its `.csproj`, the last legacy-format project in the tree) - after the three branding files have been moved out.
- `Utilities/Wix/` (60 MB), which leaves `Utilities/` empty: remove the directory too.

Three backlog tickets are waiting on exactly this deletion and will be audited against it, so leave nothing behind: `debt-ws12-hygiene-later` (the six vendored third-party assemblies named in `Setup/Files.wxs` and its `.bak`), `debt-ship-third-party-licence-notices` (which notes the WiX copy is a build tool and goes away here) and `debt-guard-internal-paths-in-tracked-files` (whose one needed path exemption is `Utilities/Wix/3.5/`). Also: `AGENTS.md` claims every `.csproj` in the tree is in the solution *but two*, one of them `Setup/Dataphor.Build/Dataphor.Build.csproj`; after this ticket that count is one.

## Continuous integration

Add a job to `.github/workflows/build.yml` - a separate job, not a step in the existing matrix, so it runs in parallel and a slow MSI build does not lengthen the test run:

- `windows-latest`, Release only, same checkout/SDK/NuGet-cache steps as the `build` job.
- `dotnet build Dataphor.slnx -c Release -p:DataphorBuildNumber=${{ github.run_number }}` (the publishes need the solution restored and built), then `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release -p:DataphorBuildNumber=${{ github.run_number }}`.
- Upload the MSI with `actions/upload-artifact`, pinned by SHA like the others.
- Note in the workflow comment that the plan's "CI publishes the MSI" (its continuous-integration bullet) is this job, and that the tag-driven release workflow is `release-checklist-and-changelog`'s.

The wixproj builds the image itself: a target before `Build` that invokes `installer/image/InstallImage.csproj` with the same `Configuration`, so that one command produces an MSI from a built solution. Keep `dotnet build Dataphor.slnx` ahead of it in CI for the restore.

## Edge cases & interactions

- **A 3.1 installation on the machine.** The whole reason the `Upgrade` element is written out. Read the built MSI's `Upgrade` table and confirm `VersionMin = 4.0.0.0`; a `FindRelatedProducts` that matched 3.1 would schedule its removal.
- **Repair and modify.** `msiexec /fa` and adding a feature after the fact must both work; that is mostly a consequence of one component per file, but the feature tree has to be a tree MSI accepts (every component in exactly one feature, no component shared between features).
- **Equal file versions.** The `NOTE` in `Directory.Build.props`: two builds with `DataphorBuildNumber` unset are both `4.0.0.0`. Early `RemoveExistingProducts` plus `IncludeMaximum`/`MigrateFeatures` covers it; check it by building the MSI twice locally with no build number and installing one over the other in `installer-test`.
- **Downgrade.** A 4.0.1 installation and then the 4.0.0 MSI must refuse with a message, not install over it or silently do nothing.
- **Instance data.** Nothing in this package writes or removes anything under `%ProgramData%`. Confirm by inspection: the `Directory` table must contain no `CommonAppDataFolder` entry.
- **Files in use.** `WixUI_FeatureTree` brings in the `FilesInUse`/`MsiRMFilesInUse` dialogs; an upgrade while Dataphoria or the client is running must offer to close them rather than require a reboot. The Windows service is `installer-service-and-firewall`'s.
- **A path with a space.** The default install folder has two. Nothing in the package may assume otherwise; the service command line is the next ticket's, and `ServiceUtility`'s own comment records that the quotes there are load-bearing.
- **The image missing or stale.** If the image folder is absent, the build must fail with something better than a `Files` glob matching nothing and an MSI with no files in it. Check what happens and make the failure explicit if it is not.
- **ICE validation.** WiX 5 runs the ICE suite by default. Build with zero suppressions; the old project suppressed `ICE45`. If an ICE has to be suppressed, say which and why in a comment at the suppression.
- **Both configurations.** A Debug MSI must build too, so that a developer can test the installer without a Release build. It is not what ships.

## How it is verified

- `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release` and `-c Debug`, both with no warnings and no ICE suppressions. Record the MSI's size.
- Build twice and diff the `Component` table's `ComponentId` values: identical.
- `msiexec /a <msi> /qn TARGETDIR=<folder>` (unelevated, exit code 0, verified to work on this toolset) and then compare the extracted tree against the install image file by file. They must match exactly, `*.pdb` excluded. Report the file count.
- Read and report, from the built MSI: the `Upgrade` table, the `Property` rows for `UpgradeCode`, `ProductVersion` and `ARP*`, that `Platform` is x64 and the package is perMachine, that no `File` row names the three dead install-log files, and that the `Directory` table has no `CommonAppDataFolder`.
- `dotnet build Dataphor.slnx` must still be clean and must not have slowed down (the installer is not in the solution).
- No new automated test here: the assertions above are one-off facts about a file this ticket creates, and `installer-test` is the work item that turns the durable ones into a fixture plus a scripted install. Do not duplicate them.

## TODO

- Confirm from WiX's release notes and licence which is the newest major without the maintenance fee; if it is not 5, stop and say so before building on it.
- Add the three extension `PackageVersion` entries to `Directory.Packages.props` with the pin's reason and date.
- `git mv` the three branding files out of `Setup/` into `installer/msi/`.
- Write `installer/msi/Dataphor.Installer.wixproj` (explicit `Compile` items; `OutputPath` under `artifacts`; the defines for version and image folder; the target that builds the image) and the `.wxs` files: the package and its upgrade rules, the directory tree, the feature tree, the `Files` harvests, the shortcuts, the registry value, the generated licence RTF and the UI variables.
- Build both configurations; run every check under *How it is verified*.
- `git rm -r Setup Utilities/Wix`, and remove the now-empty `Utilities/`.
- Add the CI job.
- Documentation, all in this commit: `docs/architecture/on-disk.md` gains the installed tree (`%ProgramFiles%\Alphora\Dataphor 4\bin`, `...\Libraries`, `...\docs`) beside the layout it already describes, then `python tools/docs-size-check/check_size.py`; `docs/migration-notes/deployment-and-hosting.md` gains an entry for the new installed location, the 64-bit Program Files move, the Start-menu folder name, the `HKLM\Software\Alphora\Dataphor\4` `InstallFolder` value and the fact that a 3.x installation is untouched by a 4.0 install, with a `Look for` cell naming the literal strings a script would contain (`Program Files (x86)\Dataphor`, `Dataphor\Dataphor`, `Alphora Dataphor`), then `python tools/docs-migration-notes/check_notes.py`; `docs/modernization-plan.md`'s `installer-msi` row marked **Done**, its repository-layout rows for `Setup/`, `Utilities/` and the pre-move-paths note updated, and the `Utilities/Wix` row of its size table closed; `docs/modernization-plan/known-defects.md`'s K16 marked fixed, item by item; `AGENTS.md`'s `Setup/` and `Utilities/Wix` rows replaced by `installer/`, and its "every `.csproj` but three" count corrected to two (`installer/image/InstallImage.csproj`, which assembles the install image, and `tools/net-spike/EngineCheck` are the two that stay out of the solution).
- In the handoff, say explicitly what the three waiting backlog tickets can now audit, and whether anything in `Setup/` was kept.
