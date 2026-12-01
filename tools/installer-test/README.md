# Testing the Dataphor installer

The installer is checked in two places, and the split is deliberate.

**`InstallerPackageTest`, in `tests/DAE.Server.Tests`,** reads a built MSI: it extracts the package with an administrative install and compares the tree with the install image file by file, and it reads the package's own tables — the upgrade range, the per-machine and 64-bit settings, the order of `RemoveExistingProducts`, the service registration and the condition that makes the service feature stand down where another product's service holds the name, the absence of any directory under `%ProgramData%`, and the absence of anything the old WiX 3.5 installer carried. It needs no elevation and changes nothing on the machine, so it runs in the ordinary test suite on every build that has a package to look at, and reports *inconclusive* on a machine that has none. That covers the mistakes that are actually likely — a file that stopped being harvested, a service row that drifted, an upgrade range widened until it would match a working 3.1 installation.

**`Test-Installer.ps1`, in this folder,** covers what only installing can show: that the service starts, that a client reaches it over the network, that an upgrade keeps a customer's data, that a repair does not fail on a service it already registered, and that an uninstall takes the product away and leaves the data behind. It is run by hand on a machine you are willing to throw away, and the result is recorded at the bottom of this page.

> **It has not yet been run end to end.** The ticket that wrote it deliberately did not install anything: the script registers a Windows service, writes to `%ProgramFiles%` and `%ProgramData%` and changes firewall and event-log state, which is not a reasonable thing for an automated run to do to somebody's machine. What *was* checked is that the script parses, that `-Validate` reports its preconditions correctly in both directions, that the sandbox configuration is well-formed and its mapping resolves, and that each assertion names the registration the installer actually writes. See **First runs** below, and add to it.

## What you need

A built MSI:

```
dotnet build installer/msi/Dataphor.Installer.wixproj -c Release
```

It lands in `artifacts/installer/release/Dataphor.msi`. A `Debug` package builds too and is for testing the installer rather than for shipping; either works here.

Optionally a second, earlier package, to make the first install an upgrade rather than a first install. Pass it as `-PreviousMsi`. Give the two different versions if you want the upgrade to be a real version change: `-p:DataphorBuildNumber=<n>` changes the displayed version, but Windows Installer compares only the first three fields of a product version, so two builds of one `VersionPrefix` are the same version as far as the upgrade logic is concerned — which the comment at the `Upgrade` element in `installer/msi/Package.wxs` explains, and which is itself worth exercising.

## In Windows Sandbox

The sandbox is the cheapest clean machine there is, and it is also the only place that proves something the rest of the suite cannot: it has **no .NET installed**, so a product that runs there is the proof that the self-contained publish the install image carries (plan decision D10) is enough.

1. Create `C:\Users\Public\Dataphor-installer-test` on the host and copy into it:
   - `Test-Installer.ps1` and `Dataphor.wsb` from this folder,
   - the MSI under test, and the earlier one if you are using one.
2. Double-click `Dataphor.wsb` (or run `Dataphor.wsb` from a prompt). Windows Sandbox opens with that folder mapped read-only at `C:\Dataphor` and a PowerShell prompt already in it. The sandbox's only account is an administrator, so the prompt is already elevated.
3. In the sandbox:

```
C:\Dataphor\Test-Installer.ps1 -Msi C:\Dataphor\Dataphor.msi -Validate
C:\Dataphor\Test-Installer.ps1 -Msi C:\Dataphor\Dataphor.msi
```

4. The firewall case is a scenario of its own, because it stops the machine's firewall service:

```
C:\Dataphor\Test-Installer.ps1 -Msi C:\Dataphor\Dataphor.msi -FirewallDisabled
```

Close the sandbox when you are done; everything it did goes with it. The mapped folder is read-only, so nothing a run does can reach the host — the script writes its msiexec logs to the sandbox's own temporary folder, and those are worth reading *before* you close the window if anything failed.

Two things the sandbox cannot answer. It is a fresh machine every time, so the upgrade-from-3.1 question — what this package does on a machine where a 3.x service already holds the name `Alphora Dataphor (Dataphor)` — needs a machine with 3.1 installed, which means the virtual machine below. And a sandbox session is not persistent, so anything about surviving a reboot has to be asked elsewhere.

## On a throwaway virtual machine

Use one when you want a case the sandbox cannot give you: a 3.1 installation side by side, a non-administrator user's view of the installed product, a reboot, or a machine with a third-party firewall. Take a snapshot first, copy the script and the MSIs onto it, run from an elevated PowerShell, and roll the snapshot back afterwards:

```
.\Test-Installer.ps1 -Msi .\Dataphor.msi -Validate
.\Test-Installer.ps1 -Msi .\Dataphor.msi -PreviousMsi .\Dataphor-previous.msi
```

**A machine where a 3.x *service* is registered is a case the main sequence declines rather than covers.** `installer/msi/Service.wxs` drops the service feature to level 0 where a service already holds the name `Alphora Dataphor (Dataphor)`, on the rule that this package never takes over a registration it did not make — so a first install there correctly registers no service, installs no `bin\DAEService.exe` and adds no firewall rule, and every service check here would fail for that reason rather than for a defect. The script makes it a precondition and says so instead of running. What is worth checking on such a machine, by hand, is the other side of that rule: that the install succeeds, that the 3.x service is untouched, and that the feature really was declined. Nothing automated covers it yet; record what you find below.

**Do not run it on a machine with a Dataphor installation you care about.** Step 3 installs over whatever 4.x is there and step 8 removes it. A *3.x* installation is a different matter and is checked rather than disturbed: the script records every Add/Remove Programs entry named Dataphor that is not a 4.x one before it starts, and checks after the install, the upgrade and the uninstall that the set is unchanged — which is the plan's "a customer's working 3.x server is left alone" requirement, and not a hypothetical one. The development machine this was written on has Dataphor 3.1.5779 installed, and `-Validate` names it.

## What a pass looks like

One numbered line per check, in step order, and a summary. The exit code is 0 only if every check passed, so this can be a release-gate step rather than something a person has to read:

```
== Step 3: installing the package under test
   msiexec /i C:\Dataphor\Dataphor.msi /qn /l*v C:\Users\...\installer-test-install-20261201-120000.log
   exit code 0; log: C:\Users\...\installer-test-install-20261201-120000.log
 12. PASS  the install returned success
...
 38. PASS  the sentinel survived the uninstall

All 38 checks passed.
```

A failure names what failed and, where it helps, what was found instead. Every expectation in the script is the other half of a declaration in `installer/msi/*.wxs` or of a constant in `src/hosts/Host/ServiceUtility.cs`, and the comment above it says which — so a check that starts failing can be read against the thing it is checking.

Run `-Validate` first. It prints the same numbered lines for the script's own preconditions — an elevated session, the packages it was given, a writable log folder, `msiexec`, this folder's sandbox configuration, and that no service outside this package already holds the name `Alphora Dataphor (Dataphor)` — and installs nothing. A failed precondition stops the run before anything is installed.

The sandbox configuration's mapped folder is *reported*, not checked: `HostFolder` is a path on the host that starts the sandbox, and this script runs on the machine under test, where it is normally absent. The line tells you which folder to create if you are about to start a sandbox.

## The three questions this script exists to settle

`installer-service-and-firewall` could not answer these, because nothing it could run was elevated. They are the reason the script is worth running even once.

| Question | Where | What a failure means |
| --- | --- | --- |
| Is the registered service image path quoted? | step 3, `the registered image path is quoted, with the instance argument` | Windows Installer builds the path itself from the service component's key path plus the `Arguments` column, and documents nothing about quoting. The default install folder has two spaces in it, so an unquoted path is split at the first one — the classic "unquoted service path" weakness. There is nothing to correct in `installer/msi/Service.wxs` if it comes back unquoted, because Windows Installer offers no image-path attribute: that is a ticket of its own. |
| Does the install succeed on a machine with no Windows Firewall service? | `-FirewallDisabled` | The firewall exception carries `IgnoreFailure="yes"` precisely so that such a machine installs *without* the rule rather than failing. If the install fails anyway, that attribute is not doing what it was added for. |
| Does a repair reconfigure an already-registered service, or fail on it? | step 7 | Neither the `ServiceInstall` table nor the `InstallServices` documentation says which, and the row is vital, so a failure there fails the repair — and Windows Installer's own resiliency can start a repair with nobody asking for one. |

## First runs

Record each end-to-end run here: the date, the machine (sandbox or virtual machine, and its Windows version), the package version, and what happened — including anything that failed and what came of it.

| Date | Where | Package | Result |
| --- | --- | --- | --- |
| — | — | — | Not yet run. The checks listed at the top of this page are what has been done so far. |
