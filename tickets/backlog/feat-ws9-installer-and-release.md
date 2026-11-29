description: Replace the old installer with one that installs, upgrades and uninstalls cleanly, registers the server as a service, and is built by the normal build; also keep ClickOnce deployment of the Windows client possible.
architecture: docs/modernization-plan.md#ws9-installer-and-release
prereq: feat-ws5-protocol-and-hosting, feat-ws6-windows-client-and-ide
tradeoffs: WiX is pinned to an older major version to avoid its maintenance fee (Q11), so the installer may miss later WiX fixes and eventually need a toolset decision of its own.
----
## What this is

An umbrella for WS9. When promoted to `plan/`, the planning agent replaces it with one ticket per work item below and deletes this file; its slug retires then. The `prereq:` above only orders planning: WS9 is cut after WS5 and WS6 have been cut, so its tickets can name their real slugs (`host-generic-host`, `ui-windows-client-runs`).

**Promote when** gate G3 holds (Phase 4).

## Work items

Scope per the plan's WS9 target list and work-item table; D10 (WiX SDK-style project, one per-machine x64 MSI from a self-contained publish, `MajorUpgrade` with the existing `UpgradeCode`).

- `installer-publish-profiles`, `installer-msi` (deletes `Setup/` and `Utilities/Wix`; fixes K16), `installer-service-and-firewall`, `installer-test` (WS3 layer L8), `installer-clickonce-client` (ClickOnce is how existing sites deploy the client, Q3), `release-checklist-and-changelog`.

Q11 is answered: pin the newest WiX major version that does not carry the "Open Source Maintenance Fee" (Dataphor is open source; commercial use is downstream). `installer-msi` establishes which version that is from the WiX release notes and licence, and records the pin and its reason beside the package reference.

Instance data under `%ProgramData%\Alphora\Dataphor` is never removed by upgrade or uninstall, and a 3.x installation is left alone side by side.

**Two facts from `host-service-registration` (2026-11-20), for `installer-msi` and `installer-service-and-firewall`.** The old installer wrote three files next to the binaries - `DAEService.InstallLog`, `DAEService.InstallState` and `InstallUtil.InstallLog` - and nothing writes or reads them any more; `Setup/Files.wxs` still carries a harvested row for the first of them (`id_Bin_DAEService_InstallLog445977006`), so the new installer must not carry any of the three forward. And registering the service no longer needs an installer class or `InstallUtil`: `ServiceUtility.Install(instanceName)` registers the service exactly as 3.1 did, and `ServiceUtility.Install(instanceName, imagePath)` registers a given binary and arguments, which is the overload an installer wants (`src/hosts/Host/ServiceUtility.cs`, assembly `Alphora.Dataphor.DAE.Host`). Whether the MSI calls that or declares a `ServiceInstall` element of its own is `installer-service-and-firewall`'s choice; either way the service name, display name, description, start type, account and command line are recorded there and in `docs/migration-notes.md`.

**Three facts from the WS6 planning pass (2026-11-28), for `installer-clickonce-client` and `release-checklist-and-changelog`.** The desktop client needs the **ASP.NET Core shared runtime** on the machine it runs on, not only the desktop one: the client library references the server assembly for the embedded in-process alias, and the server assembly has carried `<FrameworkReference Include="Microsoft.AspNetCore.App" />` since `host-generic-host`. On top of that, the client program and the IDE each carry a direct `CoreWCF.NetTcp` package reference, because an in-process alias that is *not* embedded (the default shape, and what the IDE creates on first run) hosts a full server with network endpoints in the application's own process. So a ClickOnce or MSI deployment of the client must either require that runtime as a prerequisite or publish self-contained, and the choice is this workstream's. Second, `ui-scriptaction-roslyn` replaces the removed run-time script compiler with the current one, which adds the compiler's assemblies to the client payload; that item measures and reports the size increase, so the figure will exist by the time this is cut. Third, `ui-windows-client-runs` produces a by-hand checklist of every user-interface element type with the form each was seen in, which is the natural thing for the release checklist to point at rather than restate.

## Cutting rules

Re-read the WS9 section, the runtime layout and the host as built; one ticket per work item; `prereq:` only on slugs present on the board or in `tickets/.pruned-tickets.jsonl`.
