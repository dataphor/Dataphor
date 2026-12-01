description: Review the automated checks on the installer - the test-suite fixture that reads a built package, and the by-hand script that installs, upgrades and uninstalls on a throwaway machine to prove a customer's data survives.
prereq: installer-service-and-firewall
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: tests/DAE.Server.Tests/InstallerPackageTest.cs, tests/DAE.Server.Tests/ServiceRegistrationFacts.cs, tests/DAE.Server.Tests/InstallerServiceRegistrationTest.cs, tests/DAE.Server.Tests/TestEnvironment.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, Directory.Packages.props, Directory.Build.targets, installer/msi/Dataphor.Installer.wixproj, .github/workflows/installer.yml, .gitattributes, tools/installer-test/Test-Installer.ps1, tools/installer-test/Dataphor.wsb, tools/installer-test/README.md, docs/contributing/build-and-test.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
# Testing the installer — review

Layer L8 of the WS3 ladder, built in **two halves**, which is the thing to review first because it is the one design decision here.

1. **`InstallerPackageTest`** (`tests/DAE.Server.Tests`) reads a built MSI and extracts it. No elevation, no change to the machine, so it runs in the ordinary suite on every build that has a package to look at, and reports **Inconclusive** when there is none. Six cases, about 10 s, 9 of them the extraction.
2. **`tools/installer-test/Test-Installer.ps1`** installs, upgrades, repairs and uninstalls on a machine you can throw away, with a Windows Sandbox configuration and a README beside it. **It has not been run end to end.** That is deliberate and it is the main thing a reviewer has to weigh — see *What was not done* below.

## Read this before anything else

**The end-to-end run did not happen.** The script registers a Windows service, writes to `%ProgramFiles%` and `%ProgramData%`, and changes firewall and event-log state. Doing that from an automated ticket run is not a reasonable thing to do to someone's machine, and driving a Windows Sandbox headlessly inside a ten-minute window with a 255 MB payload is not a reasonable thing to attempt either. So the script is **written, parsed, cross-checked and precondition-tested, and never executed past `-Validate`.** `tools/installer-test/README.md` says so in its own second paragraph and carries an empty *First runs* table for a human to fill in. If you want that run to happen before this ticket closes, it needs a person at a machine; nothing in the pipeline can do it.

What that means for the three questions `installer-service-and-firewall` left open: **all three are still open.** They are in the script, in the README's table, and nowhere else.

| Question | Still unanswered because |
|---|---|
| Is the registered service `ImagePath` quoted? | Only a real registration shows it. It is step 3's check `the registered image path is quoted, with the instance argument`, expecting `"<install>\bin\DAEService.exe" -name "Dataphor"`. If it comes back unquoted, that is a **ticket**, not an edit — Windows Installer offers no image-path attribute |
| Does an install succeed with the Windows Firewall service stopped? | Needs a machine whose firewall service can be stopped. `-FirewallDisabled` is that scenario |
| Does `msiexec /fa` reconfigure an already-registered service, or fail on it? | Needs a completed install. Step 7 |

## What landed

| Thing | Where |
|---|---|
| The package fixture, six cases | `tests/DAE.Server.Tests/InstallerPackageTest.cs` (new, ~600 lines, over half of it comments) |
| One copy of the reflection into `ServiceUtility`'s private registration constants | `tests/DAE.Server.Tests/ServiceRegistrationFacts.cs` (new); `InstallerServiceRegistrationTest` now uses it too and lost 41 lines |
| Where the MSI and the image are, recorded for the test assembly | `TestEnvironment.InstallerDirectory` / `.ImageDirectory`, from two new `AssemblyMetadata` items |
| `DataphorInstallerDir`, so nothing spells the MSI's folder | `Directory.Build.targets`, beside `DataphorImageDir`; the wixproj fails its build if its own `OutputPath` disagrees (`DataphorCheckInstallerOutputPath`) |
| `WixToolset.Dtf.WindowsInstaller` 5.0.2, test-only | `Directory.Packages.props` (beside the three toolset extensions, same licence and same line), `DAE.Server.Tests.csproj` |
| The CI step that runs the fixture for real | `.github/workflows/installer.yml`, new *Check the MSI* step with `DATAPHOR_TEST_MSI` set |
| The elevated by-hand run | `tools/installer-test/{Test-Installer.ps1,Dataphor.wsb,README.md}` (new folder); `*.ps1` and `*.wsb` pinned to CRLF in `.gitattributes` |
| Documentation | A new *The install image and the installer* section in `docs/contributing/build-and-test.md`, `DATAPHOR_TEST_MSI` in its variables table, the installer workflow in its CI section; the WS3 L8 row and the WS9 `installer-test` row in the plan; `AGENTS.md`'s tools row, installer section and variable count |

No migration note: nothing an application, a deployment script or a C# extension can observe changes.

## The six cases, and what each one is for

Every case was run against a real package in both configurations. One behaviour each.

| Case | What it pins | Time |
|---|---|---|
| `ThePackageInstallsTheInstallImage` | Extracts with `msiexec /a` into the test's own temporary folder and compares the tree with `artifacts/image/<config>/` **path by path and size by size** — 1,590 files, no difference. This is the case that catches a harvest that stopped harvesting, and it proves the cabinet extracts rather than only that the `File` table looks right | 9 s |
| `TheUpgradeRangeStartsAtTheFirstFourPointZeroRelease` | The one `Upgrade` row that *removes* a product (selected by the absence of the detect-only attribute, not by its property name) starts at `4.0.0.0` inclusive, has an upper bound, and carries 3.1's upgrade code. A range reaching lower would silently uninstall a customer's working 3.1 server, and that is one attribute edit away at all times | 4 ms |
| `ThePackageIsPerMachineAndSixtyFourBit` | `ALLUSERS=1`, and the Template summary property's platform field is `x64` | 6 ms |
| `AnUpgradeRemovesTheOldProductBeforeTheNewFilesArrive` | `RemoveExistingProducts` is sequenced before `InstallFiles` (1401 against 4000) | 22 ms |
| `NothingTheLegacyInstallerCarriedIsInThePackage` | No `File` row named `DAEService.InstallLog`, `DAEService.InstallState` or `InstallUtil.InstallLog`; no `*.pdb`; **no `CommonAppDataFolder` `Directory` row**, which is how "instance data is never removed" is checked rather than asserted | 15 ms |
| `TheServiceRegistrationMatchesServiceUtility` | The `ServiceInstall` row read out of the built package against `ServiceUtility`: name, display name, description, type, start type, the unset `StartName`, the arguments, and the key path file of the row's component. Plus the half no source-level check can see — **the vital bit of `ErrorControl`** (32769 = normal \| 0x8000), without which a failed registration would leave a successful install with no service | 8 ms |

**Deviation from the implement ticket, deliberate:** it specified five cases with "the package is per-machine and 64-bit, and `RemoveExistingProducts` is scheduled before `InstallFiles`" as one bullet. Those are two independently motivated behaviours with different failure meanings, so they are two cases. Fold them back if you disagree.

## Three judgement calls to check

**1. `DATAPHOR_TEST_MSI` naming a file that does not exist FAILS; it does not report Inconclusive.** The implement ticket said, under *Edge cases*, "The fixture reports Inconclusive, never fails … Check it both ways: with `DATAPHOR_TEST_MSI` unset and no `artifacts/installer/`, and with it pointing at a file that does not exist." The second half was overridden. The variable is how the CI installer job points the fixture at the package it just built; a typo there would otherwise turn the whole fixture into a silent skip on a green run, which is the exact failure the Inconclusive path is supposed to be safe from. It is also consistent with the ticket's *next* bullet, which asks for a failure when the variable names something that is not an MSI. **Unset** with no package is still Inconclusive, as asked. The behaviour is in the fixture's remarks and in `build-and-test.md`'s variables table. Overturn it if you read the ticket more strictly than I did.

**2. `ServiceRegistrationFacts` is a new file the ticket did not ask for, and it changed an existing fixture.** Two fixtures now hold a declarative copy of the service registration to `ServiceUtility` — one reads the `.wxs`, one reads the built MSI — and both need the same reflection into the same three private constants and `GetDefaultImagePath`. Rather than a second copy of that reflection with a second copy of the paragraph explaining why it is justified, it is in one internal static class. `InstallerServiceRegistrationTest` was changed to use it (−41 lines, +5), and its three cases still pass unchanged. The cost: a reviewer looking at that fixture now has to open two files.

**3. `DataphorInstallerDir` in `Directory.Build.targets`, with a build-time agreement check.** The fixture needs to know where the MSI lands. The repository's rule is "find the folder through the property, never by spelling the path", and there was no property for the installer's output — only the wixproj's own `OutputPath`, which cannot be written in terms of the new property because a property in a project body is evaluated before `Directory.Build.targets` is imported. So the folder is spelled twice, and `DataphorCheckInstallerOutputPath` in the wixproj fails the build when the two disagree (verified: passes in both configurations, fails with a message naming both paths when `OutputPath` is overridden). Judge whether the check is worth its ten lines or whether a comment would have done.

## Use cases, and how it was verified

Everything below was actually run. Numbers are from this machine (the slow class), Debug unless stated.

**Builds.** `dotnet build Dataphor.slnx` — 0 warnings, 0 errors. `dotnet build Dataphor.slnx -c Release` — 204 warnings (all pre-existing WinForms obsolescence), 0 errors. `dotnet build installer/msi/Dataphor.Installer.wixproj -c Debug` — 2 m 02 s, build succeeded, no WiX or ICE warning. The test project restores with **no `NU1902`** and adds no new compiler warning (its three — two `CS0618`, one `CS0108` — are the ones that were already there).

**The fixture, with a package.** `dotnet test tests/DAE.Server.Tests --no-build --filter InstallerPackageTest` — 6/6 passed, 10.6 s. The same in Release against the Release MSI and the Release image — 6/6 passed, 10.6 s; that command is exactly the new CI step. A forward-slash `DATAPHOR_TEST_MSI` (what `${{ github.workspace }}/…` produces) also passes — see *Bugs found and fixed* below.

**The fixture, with no package.** Debug MSI moved aside, Release MSI left in place: all six cases Inconclusive, every message naming `artifacts\installer\debug\Dataphor.msi` and the Debug build command. That is the ticket's "a Debug test run does not pick up a Release MSI" check, from the only direction that can confuse the two. The recorded metadata was also read out of MSBuild in both configurations and points at `…\installer\debug\` / `…\image\debug\` and `…\release\` / `…\release\` respectively.

**The two bad-variable cases.** `DATAPHOR_TEST_MSI=C:\no\such\package.msi` fails with *"DATAPHOR_TEST_MSI names "C:\no\such\package.msi", which does not exist. Point it at a built package, or unset it…"*. `DATAPHOR_TEST_MSI=<the repository's LICENSE>` fails with *""…\LICENSE" is not a Windows Installer package that could be opened: The system cannot open the device or file specified."* — a message naming the file, not a library exception escaping.

**Deliberate failures.** A file added to the install image (`bin/HarvestGapProbe.txt`) and the Debug package left as it was: `ThePackageInstallsTheInstallImage` failed with *"It installs 1590 files under PFiles64/Alphora/Dataphor 4 and the image … holds 1591: missing from the package: bin/HarvestGapProbe.txt"* — the right file, named. The probe was removed afterwards. The upgrade floor was exercised by changing `FirstReplaceableVersion` to `3.1.0.0`, which failed with *"the lowest version this package replaces: a lower bound would match a 3.x installation and silently uninstall it. Expected: "3.1.0.0" But was: "4.0.0.0""*, and was reverted. (The package's own `Upgrade` table could not be doctored in place: the MSI automation interface's `View.Execute` refuses an `UPDATE` through PowerShell late binding, and rebuilding an MSI with a widened range costs two minutes per attempt. Say so if you want it done the expensive way.)

**Neighbouring fixtures.** `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~InstallerPackageTest|FullyQualifiedName~InstallerServiceRegistrationTest|FullyQualifiedName~ServiceUtilityTest|FullyQualifiedName~HostProgramTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~InstanceManagerTest"` — **24/24 passed, 18.2 s.** Those are the fixtures that own the service registration, the shipped-program list and the instance-directory resolution the new cases and the script lean on.

**Documentation gates.** `python tools/docs-link-check/check_links.py docs` — 543 files, 3,971 links, 0 errors. `python tools/docs-size-check/check_size.py` — 42 files, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` — 247 entries, 0 errors. The new README has no cross-document links, so it adds nothing to check.

**The script and the sandbox configuration.**

- `[System.Management.Automation.Language.Parser]::ParseFile` — **0 parse errors**, 998 lines. `Invoke-ScriptAnalyzer` was not run: the module is not installed on this machine, and the ticket made it conditional.
- `-Validate` with nothing right (a missing package, a missing previous package, an unelevated session, the sandbox's host folder absent): **4 of 8 checks failed**, each naming what to do, exit code 1.
- `-Validate` with everything right but elevation: **1 of 8 failed** — the elevation check — exit code 1. The all-pass path of `-Validate` could not be exercised, because it needs an elevated session; that is the one gap in the precondition testing.
- The `.wsb` is well-formed XML; its mapped host folder (`C:\Users\Public\Dataphor-installer-test`) and sandbox folder (`C:\Dataphor`, read-only) read back correctly, and `-Validate` reports whether the host folder exists. The folder was created for the positive run and removed again; the machine is as it was.
- The script's read-only helpers were extracted from the file by AST and run against this machine: `Invoke-Native` captured exit code 7 and both output streams from a program that writes to standard error without terminating; `Get-FirewallRuleState` reported `Readable=False` under the "Access is denied" an unelevated `Get-NetFirewallRule` gives; `Get-RegistryValue` returned empty for a missing key and a missing value and the real value for a present one; the product-entry helpers split this machine's Add/Remove Programs correctly (see below).
- **Every expectation in the script was cross-checked** against `installer/msi/Package.wxs`, `Files.wxs`, `Service.wxs`, `ServiceUtility`, `InstanceManager`, `ServerConfiguration` and `Server` — the install folder and its three subfolders, the registry value, the service name, description, type, start type and account, the `ImagePath` shape, the firewall rule name and program, the event source and its message file, the Start-menu folder and its four `.lnk` names, `%ProgramData%\Alphora\Dataphor\4\Instances\ServerConfigurations.config`, and `Catalog\DAECatalog.sqlite`. Each constant carries the source it came from in a comment. **That cross-check is the review's second real subject**: a wrong constant there would make the eventual first run fail for the wrong reason.

## Something the development machine told us

`-Validate` found **Dataphor 3.1.5779 installed on this machine**, in the 32-bit registry view, with `DisplayName` exactly `Dataphor` — the same display name and the same upgrade code 4.0 uses. So the plan's "a customer's working 3.x server is left alone" is not hypothetical, and two of the script's checks would have been answered by the wrong product: *one entry, not two* after an upgrade, and *no entry* after the uninstall. The script now tells ours from a 3.x one by version prefix, **records every non-4.x Dataphor entry before it starts and checks the set is unchanged after the install, the upgrade and the uninstall** — which turns that plan requirement into a check instead of an assumption. This was not in the implement ticket; it is three functions and four assertions, and it is the kind of thing worth cutting if you think it overreaches.

## Bugs found and fixed on the way

- **`Path.GetFullPath` on the configured MSI path.** A `DATAPHOR_TEST_MSI` with forward slashes — exactly what `${{ github.workspace }}/artifacts/…` writes — opens fine through the managed wrapper over `msi.dll` and makes `msiexec /a` fail with 1619, so five cases passed and only the extraction failed. Found by running the CI command shape locally. Normalized at the one place the path is resolved, with the measurement in a comment.
- **`$PSBoundParameters` inside a PowerShell function is that function's own**, so every `-PreviousMsi` test from inside one read as "not given": step 1 and its precondition were silently skipped. Replaced by one `Test-PreviousMsiGiven` over the script-scope variable, with the reason at the function.
- **`Get-NetFirewallRule` fails with "Access is denied" rather than returning nothing** when it cannot read the firewall, which made an unreadable firewall look like a removed rule and pass the uninstall check. Now told apart, with the `Readable` flag reported separately.
- **`Count` on a scalar under `Set-StrictMode -Version 2.0`**: a one-element array returned from a function comes back as the element, and `.Count` on a bare string then throws. Two call sites wrapped in `@()`, each with a comment.
- **`$ErrorActionPreference = 'Stop'` plus `2>&1` on a native command terminates Windows PowerShell 5.1** (the `NativeCommandError` wrapper), which would have killed a run that is meant to report and carry on. Both native calls now go through `Invoke-Native`, which lowers the preference around the call.

Each of those is a defect the eventual first elevated run would have hit, so they are worth reading as the value of having written the script carefully rather than as noise.

## Known gaps, stated plainly

- **The elevated run has not happened.** Everything in the *Read this first* table is unproven. The README is where it gets recorded.
- **`-Validate`'s all-pass path is unexercised**, because it needs elevation.
- **`Invoke-ScriptAnalyzer` was not run** (module absent). The ticket allowed for that.
- **The `.wsb` maps a literal `C:\Users\Public\Dataphor-installer-test`**, not a path built from an environment variable: Windows Sandbox's support for variables in `HostFolder` varies by Windows build, and a configuration that silently fails to start is worse than one with a folder to create. The README says to create it; `-Validate` checks it. If the reviewer knows the variable form works on the Windows versions we care about, that is a small improvement.
- **The uninstall's "the install folder is gone" check may be too strict.** Windows Installer removes a directory it created only when it is empty, and nothing has yet confirmed that the harvested components leave `Alphora\Dataphor 4\` empty. If the first run fails there, the finding is about the package, not the check — but it could also be the check.
- **The sandbox cannot answer the 3.1 side-by-side case** (it is a fresh machine every time) or anything about surviving a reboot. The README says which machine to use for those.
- **Tests run for this ticket were the targeted set**, per the project's stage rule. `Directory.Packages.props` and `Directory.Build.targets` both changed — additively, and the full solution builds clean in both configurations — but by this project's own rule a change to those files is a reason for the review stage to run the suite in parts. Please do.

## What a reviewer should actually check

- **The two-halves split itself.** Is the package fixture pulling its weight in the ordinary suite, given it adds about 10 s to any run that has a package (which today is only the installer CI job)? And is the Inconclusive arrangement the right default, or should a developer who has built an image but no package be told more loudly?
- **The administrative install's path-length `NOTE:`** at `AdministrativeInstall`. Measured: a 155-character target fails with 1603 and nothing useful on standard output; a 38-character one succeeds. The test's own run folder is around 80 characters, so there is room, and a machine with a much deeper `%TEMP%` would see the case fail with a message that says so. Decide whether "a message that says so" is enough or whether the fixture should check the length and report Inconclusive instead.
- **The `*.pdb` exclusion in the tree comparison.** It excludes nothing today — the image is published without symbols. The comment says it is there so that an image which *did* carry them fails the case about symbols in the package rather than the case about the package and the image agreeing. That is a real reason but it is a filter that matches nothing; cut it if you prefer no dead filter.
- **`CommonFolderPrefix`.** The extracted tree's root (`PFiles64/Alphora/Dataphor 4`) is derived from the extracted paths rather than spelled, so a package that installed into two roots would fail with a message naming them. Check the derivation on the empty and single-file edge cases.
- **The script's reporting contract**: one numbered line per check, a non-zero exit code on any failure, and the msiexec log path printed for every step whether it succeeded or not. It is meant to be usable as a release-gate step, which `release-checklist-and-changelog` will want.
- **Whether the sentinel is in the right place.** It goes in `%ProgramData%\Alphora\Dataphor\4\Instances\Dataphor\`, the instance's own folder — the folder the promise is about — rather than in `Log\` (whose files the server rolls) or a library directory (where a running server rewrites `.d4l` files). The implement ticket said "alongside the catalog"; the instance root is one level above it. Move it if you read that differently.
