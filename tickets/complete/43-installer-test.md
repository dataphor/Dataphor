description: Automated checks on the installer. A test-suite fixture reads a built installer package and compares it with the files it is supposed to carry, and a by-hand script installs, upgrades, repairs and uninstalls on a throwaway machine to prove a customer's data survives all four. The by-hand script has been written and checked but not yet run on a real machine; that still needs a person.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: tests/DAE.Server.Tests/InstallerPackageTest.cs, tests/DAE.Server.Tests/ServiceRegistrationFacts.cs, tests/DAE.Server.Tests/InstallerServiceRegistrationTest.cs, tests/DAE.Server.Tests/TestEnvironment.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, Directory.Packages.props, Directory.Build.targets, installer/msi/Dataphor.Installer.wixproj, .github/workflows/installer.yml, .gitattributes, tools/installer-test/Test-Installer.ps1, tools/installer-test/Dataphor.wsb, tools/installer-test/README.md, docs/contributing/build-and-test.md, docs/modernization-plan.md, AGENTS.md
----
# Testing the installer

Layer L8 of the WS3 test ladder, built in two halves. The split is the design decision of the ticket and it survived review.

**`InstallerPackageTest` (`tests/DAE.Server.Tests`)** reads a built MSI as a database and extracts it with an administrative install. No elevation, no change to the machine, so it runs in the ordinary suite on every build that has a package to look at and reports Inconclusive when there is none. **Eight cases, about 10 s**, nine tenths of that the extraction:

| Case | What it pins |
|---|---|
| `ThePackageInstallsTheInstallImage` | Extracts with `msiexec /a` and compares the tree with `artifacts/image/<config>/` path by path and size by size — 1,590 files. Catches a harvest that stopped harvesting, and proves the cabinet extracts rather than only that the `File` table looks right |
| `TheUpgradeRangeStartsAtTheFirstFourPointZeroRelease` | The one `Upgrade` row that *removes* a product starts at `4.0.0.0` inclusive and has an upper bound. A range reaching lower would silently uninstall a customer's working 3.1 server |
| `ThePackageIsPerMachineAndSixtyFourBit` | `ALLUSERS=1`, and `x64` in the Template summary property |
| `AnUpgradeRemovesTheOldProductBeforeTheNewFilesArrive` | `RemoveExistingProducts` sequenced before `InstallFiles` |
| `NothingTheLegacyInstallerCarriedIsInThePackage` | No `DAEService.InstallLog`, `DAEService.InstallState` or `InstallUtil.InstallLog` row; no `*.pdb` |
| `ThePackageWritesNothingWhereInstanceDataLives` | No `CommonAppDataFolder` `Directory` row, which is how "instance data is never removed on upgrade or uninstall" is checked rather than asserted. **Split out in review** from the case above |
| `TheServiceRegistrationMatchesServiceUtility` | The `ServiceInstall` row read out of the built package against `ServiceUtility` — name, display name, description, type, start type, the unset `StartName`, the arguments, the key path file of its component, and the vital bit of `ErrorControl` (32769) that no source-level check can see |
| `TheServiceFeatureStandsDownOnlyWhereAnotherProductsServiceHoldsTheName` | **Added in review.** The `Condition` row that drops the service feature to level 0, with all three of its terms. Two are negations, and `installer/msi/Service.wxs` says what their loss costs: "this search turns every upgrade into a silent service removal" |

**`tools/installer-test/Test-Installer.ps1`** installs, upgrades, repairs and uninstalls on a machine you can throw away, with a Windows Sandbox configuration and a README beside it. **The end-to-end run still has not happened**, deliberately: it registers a Windows service and writes to `%ProgramFiles%`, `%ProgramData%`, the firewall and the event log, which no automated ticket run should do to somebody's machine. The script is written, parsed, cross-checked and precondition-tested, and never executed past `-Validate`. `tools/installer-test/README.md` says so and carries a *First runs* table for a person to fill in; `release-checklist-and-changelog` already lists that run as a release-checklist item, which is the right home for it.

The three questions `installer-service-and-firewall` left open are therefore **still open**, and they are in the script, in the README's table, and nowhere else: whether the registered service `ImagePath` is quoted, whether an install succeeds with the Windows Firewall service stopped, and whether `msiexec /fa` reconfigures an already-registered service or fails on it.

## Also landed

| Thing | Where |
|---|---|
| One copy of the reflection into `ServiceUtility`'s private registration constants | `tests/DAE.Server.Tests/ServiceRegistrationFacts.cs`; `InstallerServiceRegistrationTest` uses it too and lost 41 lines |
| Where the MSI and the install image are, recorded for the test assembly | `TestEnvironment.InstallerDirectory` / `.ImageDirectory`, from two `AssemblyMetadata` items |
| `DataphorInstallerDir`, so nothing spells the MSI's folder | `Directory.Build.targets`; the wixproj fails its own build if its `OutputPath` disagrees (`DataphorCheckInstallerOutputPath`) |
| `WixToolset.Dtf.WindowsInstaller` 5.0.2, test-only | `Directory.Packages.props`, beside the three toolset extensions and held at their version for the same licensing reason |
| The CI step that runs the fixture against the package it just built | `.github/workflows/installer.yml`, *Check the MSI*, with `DATAPHOR_TEST_MSI` set |
| `*.ps1` and `*.wsb` pinned to CRLF | `.gitattributes` |

No migration note: nothing an application, a deployment script or a C# extension can observe changes.

## Review findings

The implement-stage diff (`ticket(implement): installer-test`) was read before its handoff summary. The two halves were read in full, every expectation in the script was re-checked against `installer/msi/{Package,Files,Service}.wxs`, `ServiceUtility`, `InstanceManager` and `Dataphor.Cli`, and the fixture was run against real Debug and Release packages, with a package and without one.

### Major — three defects in the by-hand script, all fixed here

The script had never been run past `-Validate`, and the review found that neither of the two runs its README documents could have got past preconditions at all. All three findings resolve at one file, `tools/installer-test/Test-Installer.ps1`.

**1. The sandbox configuration's host folder was a precondition, so neither documented run could install anything.** `Test-SandboxConfiguration` checked that the `.wsb`'s `HostFolder` — the literal `C:\Users\Public\Dataphor-installer-test` — exists *on the machine running the script*. But `HostFolder` is a path on the host that *starts* the sandbox, and the script runs on the machine under test: inside the sandbox that path does not exist, and on a throwaway virtual machine neither it nor the `.wsb` itself is there, because the README's virtual-machine section says to copy the script and the MSIs and nothing else. A failed precondition stops the run ("Preconditions failed; nothing was installed", exit 1), so the main sequence was unreachable from both of the two places the README tells you to run it. Measured on this machine before the fix: `-Validate` reported the host-folder check as a failure. Fixed: the well-formedness of the `.wsb` and the presence of a mapping stay checks — they are facts about a tracked file and the same on every machine — and the mapped folder is now *reported*, with a line that says which folder to create if you are about to start a sandbox. An absent `.wsb` is a note, not a failure.

**2. `msiexec` arguments containing a space were passed unquoted.** `Invoke-Msiexec` handed `Start-Process` an argument array. Measured 2026-12-01: `-ArgumentList` joins an array with spaces and quotes nothing, so an element containing a space arrives as two arguments — proved with a `cmd.exe` redirect to a spaced path, which failed unquoted and succeeded quoted. The package path is whatever the operator passes, and `$LogDirectory` defaults to `%TEMP%`, which a user profile name can put a space in; either would have failed the step, or written no log, for a reason the message would not have named. Fixed: each argument that contains whitespace is quoted, and only those, so the command line the script prints stays one a person can paste.

**3. A machine where another product's service already holds the name had no precondition, and would have reported a dozen failures for designed behaviour.** `installer/msi/Service.wxs` drops the service feature to level 0 where a service already holds `Alphora Dataphor (Dataphor)` and no 4.x product is being upgraded — the rule that this package never takes over a registration it did not make, and 3.1 registers that very name. A first install on such a machine therefore installs no `bin\DAEService.exe`, registers no service and adds no firewall rule, and is right to do so; steps 3a to 7 of the main sequence are all about the service, so they would all have failed. The README sends the 3.x side-by-side question to a virtual machine, which is exactly a machine where this happens. Fixed: a precondition that the name is free (or that a 4.x product is installed, which makes step 3 an upgrade and keeps the feature), with a message naming the rule; the README now says what is worth checking by hand on such a machine instead, and that nothing automated covers it.

### Major — one contract left unverified, now covered

`installer/msi/Service.wxs`'s suppression condition, `DATAPHORSERVICEFOUND AND NOT DATAPHOR4FOUND AND NOT Installed`, is one `Condition` row carrying a rule whose two negated terms that file itself describes as the difference between a working upgrade and "every upgrade" becoming "a silent service removal". Neither `InstallerServiceRegistrationTest` (which never reads `Level` or `Condition`) nor the new package fixture covered it, although the same ticket argued the upgrade range deserved a case because it is "one attribute edit away at all times" — exactly the same shape of risk, with a worse failure. Added `TheServiceFeatureStandsDownOnlyWhereAnotherProductsServiceHoldsTheName`, which reads the row out of the built package. Verified both ways: it passes against both packages, and with one term removed from the expected condition it fails naming the difference.

### Minor — fixed in this pass

- **The package's most important promise was hiding inside a case about the 3.5 installer's leftovers.** The `CommonAppDataFolder` assertion — "instance data is never removed on upgrade or uninstall", checked by construction — was the third arm of `NothingTheLegacyInstallerCarriedIsInThePackage`, where nobody looking for it would find it, and the same ticket had argued for splitting two cases apart on exactly that principle. Split into `ThePackageWritesNothingWhereInstanceDataLives`.
- **Documentation that enumerated the cases.** `AGENTS.md`, `docs/contributing/build-and-test.md`, `tools/installer-test/README.md` and both plan rows said six cases and listed what the fixture reads. Updated for the two new cases, and the plan's claim that the script's "mapped folder resolves" was corrected to say it is read and reported.

### Decisions the ticket put to the reviewer

- **The two-halves split: kept.** The package half earns its ~10 s on any run that has a package, which today is only the installer CI job, and the Inconclusive default is right: nothing but that job and a developer who has just built a package has anything to read, and a louder signal would be noise on every other run.
- **`DATAPHOR_TEST_MSI` naming a missing file fails rather than reporting Inconclusive: kept**, against the implement ticket's *Edge cases* bullet. The variable is how CI points the fixture at the package it just built; a typo there would otherwise turn the fixture into a silent skip on a green run. Unset with no package is still Inconclusive. Already explained at the site and in the variables table.
- **The administrative install's path-length question: no guard added.** An Inconclusive on a long target would also swallow a genuine extraction failure that happened to be on a deep machine, and the failure message already names the cause. Recorded as an accepted-tradeoff `NOTE:` at `AdministrativeInstall`, with its revisit condition.
- **The `*.pdb` filter in the tree comparison: kept.** Measured: the image holds 1,590 files and no `.pdb`, so it excludes nothing today. Its stated reason is good — an image that did carry symbols should fail the case about symbols in the package, not the case about the package and the image agreeing — and that reason is already in the method's remarks.
- **`ServiceRegistrationFacts` and the `DataphorInstallerDir` agreement check: both kept as built.** One copy of the reflection with one copy of its justification beats two, and ten lines that turn a silent drift between two spellings of one folder into a build error are worth it.
- **`CommonFolderPrefix`: correct on the edge cases the ticket asked about.** A single path yields its folders; paths under two different roots yield the empty prefix, which the caller turns into a failure naming both roots; the empty case cannot be reached, because the caller asserts the extracted list is non-empty first. No test added — it is a helper inside a test, and testing it would be a test of a test.
- **The sentinel's placement in the instance's own folder: kept.** The instance root is the folder the promise is about; `Log\` is rolled by the server and a library directory is rewritten by one.

### Tripwires recorded, not filed

- The accepted-tradeoff `NOTE:` on the administrative install's path length, above, at `tests/DAE.Server.Tests/InstallerPackageTest.cs`.
- That nothing automated covers the service-feature suppression *on a machine* — the `MigrateFeatureStates` question `Service.wxs` already carries a `NOTE:` about. Now also in `tools/installer-test/README.md`'s virtual-machine section, as something to check by hand and record.

### No tickets filed, and why

- **The elevated end-to-end run** is work for a person at a machine, not for the pipeline, and the site is already claimed: `release-checklist-and-changelog` (in `implement/`, with `prereq: installer-test`) lists the installer's end-to-end run as a release-checklist item linking to `tools/installer-test/README.md`. Filing a second ticket for it would duplicate that.
- Everything else found was small enough to fix here. Nothing was left as a known defect.

### Other categories, explicitly

- **Resource cleanup, error handling, type safety:** nothing found. The fixture's temporary directory is deleted in a `finally`, every `Database`, `View` and `Record` is in a `using`, a package that is not a package is caught and reported by name rather than escaping as a library exception, and the script's `Invoke-Native` lowers `$ErrorActionPreference` around the one call shape that would otherwise terminate Windows PowerShell 5.1.
- **Source hygiene:** `InstallerPackageTest.cs` is 656 lines and well over half of it is comments that say why rather than what; `Test-Installer.ps1` is 1,043. Both are at the top of comfortable but neither reads as padded, and the long remarks are carrying measurements and the reasons behind constants, which is what they are for. No extraction needed.
- **Tests cut:** none. Every case pins one behaviour of the built package, and three of them (the upgrade floor, the vital bit of `ErrorControl`, the feature condition) cover failures that are one attribute edit away and silent.
- **Performance:** the only cost is the ~9 s administrative install, which is the case that proves the cabinet. `ServiceRegistrationFacts` invokes `GetDefaultImagePath` two or three times per property read; in a fixture that runs in milliseconds that is not worth a cache.

## What was run

Build first, every time; a build error is never left for CI.

- `dotnet build Dataphor.slnx` — 0 errors, 204 warnings, all the pre-existing WinForms obsolescence ones. (The implement handoff reported 0 warnings for this command; that was an incremental build replaying none, not a different warning count.)
- `dotnet build tests/DAE.Server.Tests/DAE.Server.Tests.csproj` and the same `-c Release` — 0 errors, no new warning.
- **Targeted:** `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~InstallerPackageTest|…InstallerServiceRegistrationTest|…ServiceUtilityTest|…HostProgramTest|…InstanceConfigurationTest|…InstanceManagerTest"` — **26/26 passed, 17 s**. Those are the fixtures that own the service registration, the shipped-program list and the instance-directory resolution that the new cases and the script lean on.
- **The CI step's exact shape:** `DATAPHOR_TEST_MSI=<forward-slash absolute path> dotnet test tests/DAE.Server.Tests -c Release --no-build --filter InstallerPackageTest` — **8/8 passed**.
- **With no package:** Debug MSI moved aside, all eight cases Inconclusive, every message naming `artifacts\installer\debug\Dataphor.msi` and the Debug build command; the package was restored afterwards.
- **A deliberate failure** of the new case: with one term dropped from the expected condition it failed naming the two strings. Restored and re-run green.
- **The whole suite in parts**, because `Directory.Packages.props` and `Directory.Build.targets` are in the diff and this project's stage rule asks for it there: **848, 324, 285, 72 and 52 passed, 0 failed** (84 skipped across the five — the database back ends and the sample corpora), in 3 m 30 s, 3 m 41 s, 5 m 53 s, 3 m 48 s and 3 m 26 s.
- **The script:** `[Parser]::ParseFile` — 0 errors, 1,043 lines. `-Validate` with and without `-PreviousMsi`, before and after the fixes: before, two failures (elevation and the host folder); after, one (elevation), which is correct in an unelevated session and is the only check that cannot be exercised from here. The argument-quoting loop was run against a spaced package path and a spaced log path and produces a correctly quoted command line. `Invoke-ScriptAnalyzer` was not run: the module is not installed on this machine, as the implement ticket allowed for.
- **Documentation gates:** `check_links.py docs` — 543 files, 3,971 links, 0 errors. `check_size.py` — 42 files, 0 over the limit. `check_notes.py` — 247 entries, 0 errors.

## Known gaps

- **The elevated end-to-end run has not happened**, so the three questions above are unanswered and the sandbox and virtual-machine flows have not been walked by anyone. The review fixed what reading and precondition-testing could find — including two defects that would have stopped those flows at the first step — but the run itself needs a person. `tools/installer-test/README.md` is where it gets recorded.
- **`-Validate`'s all-pass path is still unexercised**, because it needs elevation.
- **The service feature's suppression on a real machine** — that a first install declines the feature where a 3.x service holds the name, and that an upgrade of such an installation does not then steal the name — is unproven. `Service.wxs` carries the `NOTE:` and the README now names it as a by-hand check.
- **The uninstall's "the install folder is gone" check may be too strict**: Windows Installer removes a directory it created only when empty, and nothing has confirmed the harvested components leave `Alphora\Dataphor 4\` empty. If the first run fails there, read the finding as being about the package — or about the check.
- **The sandbox cannot answer the 3.1 side-by-side case or anything about surviving a reboot**; the README says which machine to use.
