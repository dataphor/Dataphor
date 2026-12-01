description: Have the installer offer to register the Dataphor server as a Windows service, open the firewall for it and create its Windows event-log source, so an operator gets a running server without hand steps and without an administrator prompt the first time anything is used.
prereq: installer-msi
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/msi/Package.wxs, installer/msi/Service.wxs, Directory.Packages.props, src/hosts/Host/ServiceUtility.cs, tests/DAE.Server.Tests/InstallerServiceRegistrationTest.cs, docs/migration-notes/deployment-and-hosting.md, docs/modernization-plan.md
difficulty: medium
----
# Service, firewall and event log

`installer-msi` installs files, shortcuts and features. This item adds the three pieces of machine state the plan's WS9 target list asks for: *"Service registration, firewall rules for the listener and instance ports, and Event Log source creation done by the installer; nothing requires elevation at first run."*

Everything here is **declarative WiX** - a `ServiceInstall`/`ServiceControl` pair, a firewall exception from `WixToolset.Firewall.wixext`, an event source from `WixToolset.Util.wixext`. No custom action. Windows Installer then owns the rollback: a failed install undoes the registration, and an uninstall removes it, which a custom action calling into our own code would have to reimplement.

## Why not call `ServiceUtility.Install`

`host-service-registration` left `ServiceUtility.Install(instanceName, imagePath)` (`src/hosts/Host/ServiceUtility.cs`, assembly `Alphora.Dataphor.DAE.Host`) as "the overload an installer wants", and the umbrella left the choice open. The choice is **`ServiceInstall`**, for rollback and because a deferred custom action that needs the host's own self-contained runtime to be already laid down is a sequencing problem nobody needs. `ServiceUtility` keeps its place: it is what `DAEService.exe -i`, `dataphor server install` and the tray utility use, and it stays the definition of *what a Dataphor service registration looks like*.

Which makes the registration a **compatibility surface shared by two subsystems that the compiler cannot connect**. Everything the MSI registers has to be what `ServiceUtility` registers, because an operator may later re-register with the command-line tool, because the tray utility reads the registration, and because a 3.1 registration is the baseline all of it was matched to:

| | Value | Source |
|---|---|---|
| Service name and display name | `Alphora Dataphor (Dataphor)` | `ServiceUtility.GetServiceName` |
| Description | `Provides platform services for Dataphor applications.` | `ServiceUtility.ServiceDescriptionText` (private) |
| Type | own process | `SERVICE_WIN32_OWN_PROCESS` |
| Start | automatic | `SERVICE_AUTO_START` |
| Error control | normal | `SERVICE_ERROR_NORMAL` |
| Account | LocalSystem | `null` service start name |
| Command line | `"<install>\bin\DAEService.exe" -name "Dataphor"` | `ServiceUtility.GetDefaultImagePath` |

The quoting of the path is not decoration: `ServiceUtility`'s own comment records that without the quotes the service control manager splits the path at the first space, and the default install folder has two. Check what MSI actually writes - `ServiceInstall` builds the image path from the component's key file and appends `Arguments` - and if the result is not quoted the same way, fix it in the `.wxs` and say so.

A **test** keeps the two in step, in the way `ServiceUtilityTest` already keeps `ServiceUtility.EventLogSource` in step with `Engine.ServerSourceName`: a fixture that reads the installer's `.wxs` from `TestEnvironment.RepositoryDirectory` and asserts the `ServiceInstall` element's name, display name, description, type, start, error control, account and arguments against `ServiceUtility` - the name through the public `GetServiceName("Dataphor")`, the description through reflection on the private constant (the repository has no `InternalsVisibleTo` convention, and `tests/Dataphor.Benchmarks` already reaches a private member this way on purpose). It needs no MSI, no elevation and no Windows service, and it is the one assertion in WS9 that catches the drift that would actually hurt: somebody editing one of the two and not the other. This is the test this ticket owes under the project's testing rule; do not add others for the wiring.

## The default-instance option

The service feature is a feature of its own, nested under Server, selected by default - **except** on a machine that already has a service named `Alphora Dataphor (Dataphor)` that is not ours, where it is forced off with a feature description saying why.

Detection needs no custom action:

```xml
<Property Id="DATAPHORSERVICEFOUND">
  <RegistrySearch Id="DataphorServiceSearch" Root="HKLM"
                  Key="SYSTEM\CurrentControlSet\Services\Alphora Dataphor (Dataphor)"
                  Name="ImagePath" Type="raw" />
</Property>
```

and the feature's condition sets `Level="0"` when `DATAPHORSERVICEFOUND AND NOT DATAPHOR4FOUND AND NOT Installed`.

Both of the extra terms matter. `DATAPHOR4FOUND` is the property `installer-msi`'s `Upgrade` element sets when a 4.x product is being upgraded: **on an upgrade the service it finds is our own**, and suppressing the feature then would unregister the service the operator is upgrading. `NOT Installed` keeps a repair or a modify from doing the same. Without those two terms this search turns every upgrade into a silent service removal, which is the sort of defect an installer gets to commit once.

What is left over is the case the plan actually asked for: a 3.1 server registered under the same service name. 3.1 and 4.0 collide three ways - the same service name `Alphora Dataphor (Dataphor)`, the same default instance port 8061 (`ServerConfiguration.DefaultPortNumber`) and the same listener port 8060 (`ListenerServiceHost`) - so the two cannot both *run* a default instance whatever the installer does. Files side by side is what "side by side" can mean; the instance folders already separate (`%ProgramData%\Alphora\Dataphor\3\...` against `...\4\...`). So the installer declines to register rather than fighting over the name, and says so where the operator is choosing features. An operator who wants both running registers the 4.0 server under another instance name with `dataphor server install --instance <name>` after setting that instance's port - which is a documented path, not an installer feature.

No instance is created by the MSI. It does not have to be: a host started for an instance the machine's list does not carry **adds it** with `ServerConfiguration.DefaultInstance`, whose library directory is `<install>\Libraries` and whose port is 8061 - so the first start of the registered service creates the instance, the catalog and the log under `%ProgramData%\Alphora\Dataphor\4\Instances\Dataphor\`, with an empty catalog for the application's rebuild scripts to populate. That is also how the MSI stays out of `%ProgramData%` entirely, which is what makes "never removed on upgrade or uninstall" true by construction rather than by a careful uninstall sequence.

`ServiceControl`: start on install, stop and remove on uninstall, `Wait="yes"`. A service that cannot start must fail the install visibly rather than leave a registered service that never ran.

## Firewall

One **program-based** rule, from `WixToolset.Firewall.wixext`, in the service feature:

```xml
<fw:FirewallException Id="DataphorServer" Name="Dataphor Server"
                      Program="[#DAEService.exe]" Scope="any" Profile="all"
                      Protocol="tcp" />
```

Program-based rather than two port rules, although the plan's bullet names the ports. The listener (8060) and the instance endpoint (8061) are served by the same process, so one program rule covers both, and it keeps covering them after an operator changes the instance's port - where a port rule would silently stop matching and leave a server nothing can reach. The cost is that it covers *only* that executable: the console host `DAEServer.exe`, `dataphor server run` and a client or IDE hosting a non-embedded in-process alias get Windows's own prompt, as they do today. Record that cost in a comment at the element and in the migration note.

## Event-log source

`util:EventSource`, source `Dataphor Server`, log `Dataphor` - the names in `Engine.ServerSourceName` and `Engine.ServerLogName`, which `ServiceUtility.EventLogSource` copies and `ServiceUtilityTest` already pins.

The server creates the source itself in `Server.StartLog` when it is running elevated, so why install it? Because of what happens before that: `DataphorHost.AddEventLog` (`src/hosts/Host/DataphorHost.cs`) deliberately *skips* the event-log provider when the source does not exist - its comment says writing to a missing source would create one under the host program's name and split a deployment's entries between two sources - so on a fresh installation the first service start writes none of its host lifecycle lines to the event log, and later ones do. Creating the source at install time closes that gap, and it is also what lets a server hosted by an unelevated session log at all.

`EventMessageFile`: use `%SystemRoot%\System32\EventCreate.exe`, the ordinary choice for an installer-created source, rather than guessing which message file .NET's own `EventLog.CreateEventSource` writes on .NET 10. The thing to check is the symptom, not the registry value: after installing, make the host write an event and confirm the Event Viewer shows the message instead of *"The description for Event ID ... cannot be found"*. If it cannot, read what `EventLog.CreateEventSource(Engine.ServerSourceName, Engine.ServerLogName)` writes from an elevated prompt on a scratch source name and match it.

The source is removed on uninstall. The log's own `.evtx` file under `%SystemRoot%\System32\winevt\Logs` is not, which is fine - and in any case the durable record of a server's life is its own log file in the instance folder, which nothing in WS9 removes.

## Edge cases & interactions

- **Upgrade over a 4.x installation.** `installer-msi` schedules `RemoveExistingProducts` early, so the old product's service is stopped and unregistered before the new files land, then re-registered. Two consequences to check and to document: the service is briefly absent during the upgrade, and **an operator's changes to the service - a start type set to Manual through the tray utility, a different log-on account - are reset to the installer's defaults**. The instance, its catalog and its logs are untouched.
- **Upgrade while the service is running.** Must not require a reboot. `ServiceControl` stopping on remove is what makes the files replaceable; verify no `FilesInUse` prompt names the service executable.
- **A 3.1 service on the machine.** The suppression above, and the one thing to get right: an upgrade must *not* be suppressed. Test the three cases - no service, a foreign service, our own service - by setting `DATAPHORSERVICEFOUND` and `DATAPHOR4FOUND` on the command line and reading the resulting feature levels, which needs no real service.
- **A non-default instance name.** Nothing in the MSI registers one. Check that `dataphor server install --instance <name>` against the installed `bin\` still produces exactly the registration it produced from the layout, and that the MSI's own service and that one coexist.
- **Uninstall with the service running.** Stops it, removes the registration and the firewall rule and the event source, and leaves `%ProgramData%\Alphora\Dataphor\4\` exactly as it was. The last part is the one to state plainly in the handoff, because it is the promise a customer's data depends on.
- **Uninstall with the service already removed by hand.** `dataphor server uninstall` and then an MSI uninstall must not fail.
- **An unelevated install.** A perMachine package elevates; the point of the bullet is that *first run* needs no elevation. After installing, confirm from an ordinary user session that the tray utility reads the service's status and start mode without prompting (`ServiceUtility.GetServiceAutoStart` was fixed for exactly this in `host-service-registration`) and that the client and IDE start.
- **The service account.** LocalSystem, as 3.1 registered. It is what lets the first start create `%ProgramData%\Alphora\Dataphor\4\` and write the catalog. Changing it is out of scope and would need the folder's permissions handled; say so rather than leaving it unsaid.
- **Rollback.** Fail the install deliberately after the service is registered (an unresolvable launch condition, or a missing file) and confirm the service, the firewall rule and the event source are all gone afterwards.
- **The firewall extension on a machine with the firewall service disabled.** `FirewallException` must not fail the install there. Check what WiX 5's element does and, if it fails, condition it.

## How it is verified

- The new fixture passes: `dotnet test tests/DAE.Server.Tests --no-build --filter InstallerServiceRegistrationTest`. Run `ServiceUtilityTest` beside it, since it is the fixture that owns the other half of this agreement.
- `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release`, no warnings, no ICE suppressions.
- From the built MSI, read and report the `ServiceInstall`, `ServiceControl`, `MsiFirewallException` (or whichever table the extension writes) and the event-source registry rows, and the `Feature` table's `Level` for the service feature.
- The feature-level cases from *Edge cases & interactions*, driven by properties on an `msiexec /a` or a log-only run - no real service needed.
- The elevated end-to-end run (install, service starts, connect, upgrade, uninstall, `%ProgramData%` intact) is `installer-test`'s, and it is where the event-log rendering and the rollback case are proved on a real machine. Do here what can be done without changing this machine's state, and say in the handoff exactly which checks were left to that ticket.

## TODO

- Add the `WixToolset.Firewall.wixext` reference to the wixproj if `installer-msi` did not already need it, with its `PackageVersion` entry.
- Write `installer/msi/Service.wxs`: the service feature, the `RegistrySearch` and its condition, `ServiceInstall`/`ServiceControl`, `fw:FirewallException`, `util:EventSource`, each with a comment saying what it matches in `ServiceUtility` and why.
- Add `tests/DAE.Server.Tests/InstallerServiceRegistrationTest.cs` and make it fail first, by changing one attribute in the `.wxs`, before making it pass.
- Build the MSI; run every check under *How it is verified*.
- Migration note in `docs/migration-notes/deployment-and-hosting.md`, in the same commit: the installer registers the service (name, description, start type, account, command line - the registration 3.1 made, so nothing re-registers), opens the firewall for the service executable only, creates the event-log source; an upgrade resets operator changes to the service's start type and account; the service feature is declined automatically where a 3.x service holds the name, and what an operator does who wants both running. `Look for` names the literal strings a script would contain: `Alphora Dataphor (Dataphor)`, `DAEService.exe`, `installutil`, `Dataphor Server`, `8060`, `8061`. Then `python tools/docs-migration-notes/check_notes.py`.
- Mark the `installer-service-and-firewall` row of the WS9 table **Done**, saying what the MSI registers and what it deliberately leaves to `dataphor server install`.
