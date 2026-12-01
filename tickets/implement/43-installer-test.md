description: Check the installer automatically - both what can be checked from an ordinary build, and a scripted run on a clean machine that installs, upgrades and uninstalls and confirms that a customer's data survives all three.
prereq: installer-service-and-firewall
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: tests/DAE.Server.Tests/InstallerPackageTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, Directory.Packages.props, tools/installer-test/Test-Installer.ps1, tools/installer-test/Dataphor.wsb, tools/installer-test/README.md, docs/modernization-plan.md, docs/contributing/build-and-test.md
difficulty: medium
----
# Testing the installer

Layer L8 of the WS3 test ladder: *"Install the MSI on a clean VM or Windows Sandbox, start the service, connect, upgrade from the previous build, uninstall"*, described there as scripted and a release gate rather than a per-commit check.

That description is right about the end-to-end run, and it leaves a lot of the installer checkable much more cheaply. So this item builds **two** things, and the split is the point:

1. **A fixture in the ordinary test suite** that reads the built MSI and extracts it, with no elevation and no change to the machine. It catches the mistakes that are actually likely - a file missing from the package, a wrong upgrade range, a service row that drifted, the package losing its 64-bit or per-machine setting - on every run of the suite that has an MSI to look at.
2. **A scripted elevated run** for the release gate, with a Windows Sandbox configuration, which is the only way to prove the parts that are about machine state: the service starting, a client connecting, an upgrade preserving instance data, an uninstall leaving it behind.

A self-contained package is what makes the second one simple: a Windows Sandbox has no .NET installed and needs none, so the sandbox run is also the proof that decision D10 bought what it was supposed to buy.

## 1. The fixture

`tests/DAE.Server.Tests/InstallerPackageTest.cs`, using `WixToolset.Dtf.WindowsInstaller` (version 5.0.2, matching the toolset `installer-msi` pinned) to read the MSI's tables, and `msiexec /a <msi> /qn TARGETDIR=<temp>` to extract the installed tree. Both work unelevated - measured 2026-12-01, the administrative install returned exit code 0 from an ordinary session and wrote the full directory tree.

**Finding the MSI.** `DATAPHOR_TEST_MSI` if it is set, else `artifacts/installer/<configuration>/Dataphor.msi` under `TestEnvironment.RepositoryDirectory`. When there is no MSI the whole fixture reports **Inconclusive** with a message saying which command builds one - exactly how `LiveDeviceTest` and the other fixtures that need something outside the build behave. That is what keeps `dotnet test Dataphor.slnx` green for everyone who has not built an installer, while the CI installer job (which has one) runs the fixture for real.

The cases, one behaviour each:

- **The package installs the image.** Extract with the administrative install and compare the extracted tree with the install image folder for the same configuration, path by path: same set, same sizes, `*.pdb` excluded. This is the case that catches a harvest that stopped harvesting - and `installer-publish-profiles`' own guard already ties the image to the runtime layout, so the three are chained: layout, image, package.
- **The upgrade range starts at 4.0.0.** Read the `Upgrade` table: the one non-detect row has `VersionMin` `4.0.0.0` and the upgrade code `B08DF609-D4F8-48CF-9620-A7F65D080EAB`. A row that would match 3.1 is the defect that silently uninstalls a customer's working 3.1 server, and it is a one-line edit away at all times.
- **The package is per-machine and 64-bit**, and `RemoveExistingProducts` is scheduled before `InstallFiles`.
- **Nothing dead is carried forward.** No `File` row named `DAEService.InstallLog`, `DAEService.InstallState` or `InstallUtil.InstallLog`; no `*.pdb`; no `Directory` row for `CommonAppDataFolder`, which is how the package's never-touching-instance-data promise is checked rather than asserted.
- **The service registration still matches `ServiceUtility`.** `installer-service-and-firewall` pins this against the `.wxs`; here it is read out of the built package, which is one step closer to what ships. One case, comparing the `ServiceInstall` row's name, display name, description, start type, account and arguments with `ServiceUtility`.

Nothing else. The shortcut rows, the feature titles and the bitmap variables are wiring, and a test over them would be a second copy of the `.wxs`.

## 2. The scripted run

`tools/installer-test/Test-Installer.ps1`, with `tools/installer-test/Dataphor.wsb` (a Windows Sandbox configuration that maps the folder holding the MSIs and the script read-only) and a `README.md` saying how to run both and what a pass looks like.

The script takes `-Msi <path>` and optionally `-PreviousMsi <path>`, needs an elevated session, and does, in order:

1. If `-PreviousMsi` was given, install it quietly and check it succeeded.
2. Create a sentinel: start the service (or the console host) once so that the instance folder exists, then write a file into `%ProgramData%\Alphora\Dataphor\4\Instances\Dataphor\` whose survival is what "instance data is never removed" means.
3. Install `-Msi` quietly with a verbose log. Assert: exit code 0; the three folders under `%ProgramFiles%\Alphora\Dataphor 4\`; the service registered with the expected configuration; the firewall rule present; the event-log source present; the Start-menu folder and its shortcuts; the `HKLM\Software\Alphora\Dataphor\4` `InstallFolder` value.
4. The service is `Running`. Then **connect**: `bin\dataphor.exe d4 eval "1+1" --host localhost --instance Dataphor` over the network, which exercises the service, its port and the CoreWCF listener, not just the file copy. Then make the host write an event and confirm the Event Viewer renders the message rather than *"The description for Event ID ... cannot be found"*.
5. The instance exists in `%ProgramData%\Alphora\Dataphor\4\Instances\ServerConfigurations.config` with `<install>\Libraries` as its library directory, and the catalog file is there.
6. Upgrade: install `-Msi` again (or a higher-versioned build of it). Assert one product in Add/Remove rather than two, the sentinel still there, the service running, and the recorded version updated.
7. Uninstall. Assert: the install folder gone; the service, firewall rule, event source and Start-menu folder gone; `%ProgramData%\Alphora\Dataphor\4\` and the sentinel **still there**.
8. Print a numbered pass/fail line per assertion and set a non-zero exit code on any failure, so that it can be a release gate step and not a thing someone reads.

The script must also be runnable as `-Validate`, which checks its own preconditions (elevated, the MSIs exist, the sandbox configuration's paths resolve) and exits - so that the script can be exercised without installing anything.

**Three checks the `installer-service-and-firewall` review could not make, because nothing it could run was elevated.** They belong to step 3 and step 6 above, and the first is the only one that could still turn into a defect in the work that ticket landed.

- **Is the registered image path quoted?** Windows Installer builds it from the service component's key path plus the `Arguments` column, and documents nothing about quoting; an unquoted path is split at the first space, and the default install folder has two. Read `ImagePath` from `HKLM\SYSTEM\CurrentControlSet\Services\Alphora Dataphor (Dataphor)` and assert it is exactly `"<install>\bin\DAEService.exe" -name "Dataphor"`. It was measured indirectly from this machine's cached MSI databases - every MSI-registered service whose key path contains a space has a quoted `ImagePath` - but no local sample had arguments. If it comes back unquoted there is nothing to correct in `installer/msi/Service.wxs`, because Windows Installer offers no image-path attribute, so that becomes a ticket of its own rather than an edit here.
- **Does the firewall exception survive a machine whose Windows Firewall service is disabled?** It carries `IgnoreFailure="yes"` precisely so that such a machine installs without the rule instead of failing. Disable or stop that service in the sandbox, install, and assert exit code 0 and no rule.
- **Does a repair reconfigure an already-registered service, or fail on it?** Neither the `ServiceInstall` table nor the `InstallServices` documentation says which, and the row is `Vital="yes"`, so a failure there fails the repair - and Windows Installer's own resiliency can start a repair without anyone asking for one. Run `msiexec /fa` over a completed install and assert it succeeds with the service still registered.

**This ticket does not run the elevated script on the development machine.** It installs a service, writes to `%ProgramFiles%` and `%ProgramData%`, and changes firewall and event-log state; doing that from an automated ticket run is not a reasonable thing to do to someone's machine, and a Windows Sandbox session driven headlessly inside a ten-minute window with a 255 MB payload is not a reasonable thing to attempt either. What this ticket owes instead:

- the script parses, checked with `[System.Management.Automation.Language.Parser]::ParseFile` (and `Invoke-ScriptAnalyzer` if the module happens to be present);
- `-Validate` runs and reports correctly, both when the preconditions hold and when they do not;
- the `.wsb` file is valid XML and its mapped paths resolve;
- every assertion in the script is cross-checked against this ticket and the two before it, so that the script asserts the registration those tickets actually wrote rather than what someone remembered;
- the `README.md` says, in one short paragraph each, how to run it in a sandbox, how to run it on a throwaway virtual machine, and that it has not yet been run end to end - with the first run recorded there when a human does it.

Say all of that plainly in the handoff. A review that reads "installer tested" and finds the end-to-end run never happened is worse than one that reads what this paragraph says.

## Edge cases & interactions

- **No MSI built.** The fixture reports Inconclusive, never fails and never skips silently. Check it both ways: with `DATAPHOR_TEST_MSI` unset and no `artifacts/installer/`, and with it pointing at a file that does not exist.
- **`DATAPHOR_TEST_MSI` pointing at something that is not an MSI.** Fails with a message naming the file, not with a library exception.
- **Debug and Release MSIs.** The fixture's default path follows the test run's configuration. Check that a Debug test run does not pick up a Release MSI and compare it against the Debug image.
- **The administrative install's temporary folder.** Under the test's own temporary directory, removed afterwards even when a case fails, and never under `%ProgramFiles%`. It also drops a copy of the MSI itself beside the extracted tree (measured); the comparison must ignore that.
- **Two test runs at once.** The extraction folder is unique per run, so a parallel CI matrix cannot have two runs writing one folder.
- **The DTF package in the main test project.** It is a thin managed wrapper over `msi.dll` and Windows-only; the fixture is `[SupportedOSPlatform("windows")]` like `ServiceUtilityTest`. Confirm the project still restores with no `NU1902` and the suite still builds with no new warning.
- **CI.** The installer job built by `installer-msi` runs this fixture after building the MSI: `dotnet test tests/DAE.Server.Tests -c Release --filter InstallerPackageTest` with `DATAPHOR_TEST_MSI` set. Add that step in this ticket.
- **The sentinel file and a server that rewrites its folder.** Put the sentinel somewhere a running server will not tidy away - alongside the catalog, not inside a folder the server mirrors - and say in the script's comment why that spot was chosen.

## How it is verified

- `dotnet build Dataphor.slnx` clean; `dotnet test tests/DAE.Server.Tests --no-build --filter InstallerPackageTest` with an MSI built (every case passing, with its numbers in the handoff) and again without one (every case Inconclusive).
- Run `ServiceUtilityTest` and `HostProgramTest` beside it: they are the fixtures that own the registration and the shipped-program list the new cases lean on.
- The script and sandbox checks listed above.
- Make at least one case fail on purpose - add a file to the image, or widen the upgrade range - and confirm the message names the right thing. A fixture that cannot fail is not a test.

## TODO

- Add `WixToolset.Dtf.WindowsInstaller` to `Directory.Packages.props` and to `tests/DAE.Server.Tests`.
- Write `InstallerPackageTest`: MSI discovery with the Inconclusive path first, then the five cases.
- Write `tools/installer-test/Test-Installer.ps1`, `Dataphor.wsb` and `README.md`.
- Add the fixture step to the CI installer job.
- Run everything under *How it is verified*, including the deliberate failures.
- A section in `docs/contributing/build-and-test.md` on how the installer is built and checked, linking `tools/installer-test/README.md`.
- Mark the `installer-test` row of the WS9 table **Done**, and say in it which checks are automated, which need an elevated machine, and that the end-to-end run is recorded in that README rather than in CI.
- No migration note: nothing an application or a deployment script can observe changes here.
