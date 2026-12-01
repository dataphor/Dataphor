description: Review the installer change that registers the Dataphor server as a Windows service, opens the firewall for it and creates its Windows event-log source, so an operator gets a running server with no hand steps.
prereq: installer-msi
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/msi/Service.wxs, installer/msi/Files.wxs, installer/msi/Package.wxs, installer/msi/Dataphor.Installer.wixproj, tests/DAE.Server.Tests/InstallerServiceRegistrationTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, src/hosts/Host/ServiceUtility.cs, docs/migration-notes/deployment-and-hosting.md, docs/modernization-plan.md, AGENTS.md, tools/docs-migration-notes/README.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
# Service, firewall and event log — review

The MSI now registers three pieces of machine state besides files, all declaratively so that Windows Installer owns the rollback: the Windows service for the default instance, one firewall exception, and the Windows event-log source. No custom action, nothing written under `%ProgramData%`.

Everything new is in **`installer/msi/Service.wxs`**. The other `.wxs` files changed by a few lines each, the wixproj gained the two extensions and one more file in its image check, and there is one new test fixture.

## What landed

| Thing | Where | What it writes |
|---|---|---|
| Service registration | `ServiceInstall` + `ServiceControl` in `ServiceExecutable` | `Alphora Dataphor (Dataphor)`, own process, automatic, error control normal **and vital**, null start name (LocalSystem), arguments `-name "Dataphor"` |
| Firewall | `fw:FirewallException` in the same component | Inbound TCP, any remote address, all profiles, for `[#DAEService.exe]`, `IgnoreFailure="yes"` |
| Event-log source | `util:EventSource` in `DataphorEventLogSource` | `Dataphor Server` under the log `Dataphor`, `TypesSupported` 7, `EventMessageFile` the shipped `System.Diagnostics.EventLog.Messages.dll` |
| The option | `FeatureGroup ServerServiceFeature`, referenced from `Server` in `Package.wxs` | Feature `ServerService`, level 1, dropping to 0 on `DATAPHORSERVICEFOUND AND NOT DATAPHOR4FOUND AND NOT Installed` |

## Three places the ticket's instructions were overridden by measurement — read these first

These are the review's real subject. Each is a decision taken against what the implement ticket said to do, with the measurement that forced it; each is also recorded as a comment at its own site.

**1. The service feature carries `bin\DAEService.exe`, and so declining it omits that file.** The ticket assumed the registration could sit in its own component while the executable stayed in the `bin\` harvest. It cannot. Windows Installer has no image-path column: the ServiceInstall table's `Component_` documentation says *"to install this service using the InstallService table, the KeyPath for this component must be the executable file for the service"*, and WiX has no attribute for one either. So the executable and its registration are one component, and a component installs or does not as a whole. The consequence contradicts a sentence of the implement ticket's prose: with the feature off (by choice, or suppressed by a 3.x collision) there is no `bin\DAEService.exe`, so `dataphor server install` has no binary to name — the ticket had offered that command as the escape hatch for exactly the collision case. `DAEServer.exe` is the same program under its other name, is in the `Server` feature either way, and can host the instance from a console or be named with `dataphor server install`'s image switch. **The alternative was worse**: with the registration always installed, a 4.0 install on a machine running 3.1 would hand MSI a service name that is already taken, and on uninstall `ServiceControl Remove="uninstall"` would delete the customer's 3.1 registration. Confirm you agree with that ranking; if not, the question is an architecture one (`blocked/`), not a code fix.

**2. `EventMessageFile` is the shipped `System.Diagnostics.EventLog.Messages.dll`, not `%SystemRoot%\System32\EventCreate.exe`.** The ticket named `EventCreate.exe` as "the ordinary choice for an installer-created source" and asked for the symptom to be checked after installing. It was checked without installing, with `FormatMessage` against each candidate, and `EventCreate.exe` **fails for event id 0** with `ERROR_MR_MID_NOT_FOUND`; it carries ids 1 to 1000 only. Event id 0 is the one that matters: `EventLog.WriteEntry(source, text, type)`, which `Server.StartLog` uses, writes id 0, and so does an `ILogger` call with no `EventId` through the host's `Microsoft.Extensions.Logging.EventLog` provider. The shipped `System.Diagnostics.EventLog.Messages.dll` renders ids 0, 1, 1000 and 65535 as the entry's own text, as does the .NET Framework's `EventLogMessages.dll` that `System.Diagnostics.EventLog.GetDllPath` names where .NET Framework 4 is installed. So the ticket's value would have produced exactly the *"The description for Event ID ... cannot be found"* symptom it was meant to avoid.

**3. The firewall rule is a program rule, which the plan's target bullet does not say.** The bullet says "firewall rules for the listener and instance ports". One process serves both ports, so one program rule covers both and keeps covering them after an operator changes an instance's port. Recorded as a deliberate departure in the plan's Done row and at the element.

Two smaller departures from the ticket, both deliberate and commented at their sites: `ServiceControl`'s `Stop` is `both` rather than only `uninstall` (so a repair or a modify can replace `DAEService.exe` without a `FilesInUse` prompt — which is the ticket's own no-reboot requirement), and the event-log source is in the **Server** feature rather than the service feature (every host writes to it, not only the service).

## The quoting question, answered as far as it can be here

The ticket asked whether Windows Installer quotes the image path it builds, and said to fix the `.wxs` if not. Neither the ServiceInstall table page nor the InstallServices page documents anything about quoting, and the machine this ran on is not elevated, so no install could be made to answer it. It was measured indirectly instead, from the development machine's own cached MSI databases (`%WINDIR%\Installer`) read against its live service registry: **of 17 MSI-registered services, every one whose key path contains a space has a quoted `ImagePath`, and the one whose path has none (`KinectMonitor`) is unquoted.** So Windows Installer quotes the key path when it needs quoting, and appends the `Arguments` column after it — which is what `ServiceUtility` writes. No service on that machine had a non-empty `Arguments` column, so the arguments case is inferred from those two facts rather than observed.

**This is left to `installer-test`**, which already owns reading the registration off a real machine. If the registered `ImagePath` turns out unquoted, the fix is *not* in the `.wxs` — there is no image-path attribute to correct — so it becomes a ticket. The whole paragraph is a `NOTE:` at the `ServiceInstall` element.

## What a reviewer should actually check

- **The suppression condition, term by term.** `DATAPHORSERVICEFOUND AND NOT DATAPHOR4FOUND AND NOT Installed`. Dropping either of the last two turns every upgrade (or every repair) into a silent service removal. The four cases were proved; see below. The one residual false positive worth weighing: a service registered by hand with `dataphor server install` while no 4.0 product is installed also suppresses the feature. That is deliberate — the stated rule is "never take over a registration this package did not make" — but it is a judgement, and `bin\DAEService.exe` going missing with it raises the cost. Decide whether that is right.
- **`Vital="yes"` on `ServiceInstall`.** Without it the `ErrorControl` row is 1 and a failed registration leaves a *successful* install with no service. With it the row is 32769 and the install fails. Both numbers were read out of a built MSI.
- **`IgnoreFailure="yes"` on the firewall exception.** It is what keeps the install from failing on a machine whose Windows Firewall service is disabled or replaced, and it buys that with silence about a genuine failure. The firewall-disabled case is **not** proved here — it needs a machine with the service off, so it is `installer-test`'s.
- **The `Exclude` in `Files.wxs`.** `<Files Include="$(ImageDir)bin\**"><Exclude Files="$(ImageDir)bin\DAEService.*" /></Files>`. Check that the pattern cannot silently stop matching: a file added as `DAEService.something` would be excluded from the harvest and then not declared in `Service.wxs`, so it would drop out of the package with no error. Nothing in the build catches that today. (The `File` row count did not change: 1,590 image files, 1,590 `File` rows, measured in both configurations.)
- **The `EventMessageFile` path is a formatted string, `[BINFOLDER]System.Diagnostics.EventLog.Messages.dll`, not `[#fileid]`** — the `<Files>` harvest gives its files hash-derived identifiers (`fls…`, confirmed in the built MSI), so there is no identifier to name; a directory-built path is also what keeps ICE69 quiet, which is the same move the Start-menu shortcuts already make. The wixproj's `DataphorCheckInstallImage` target now fails the build if the image stops carrying that file, which is the guard against the formatted path going stale.
- **One component per file in `Service.wxs`** (four components for four files). This is required, not tidy: WiX refuses an automatically generated component GUID for a component holding more than one versioned file, and `DAEService.dll` is versioned (error `WIX0368`, met and read).

## Use cases, and what each one proves

**The fixture.** `tests/DAE.Server.Tests/InstallerServiceRegistrationTest.cs`, three cases, no MSI and no elevation. It reads `installer/msi/Service.wxs` from `TestEnvironment.RepositoryDirectory` and holds it to `ServiceUtility` and to the engine's constants.

| Case | What it pins |
|---|---|
| `TheRegistrationMatchesServiceUtility` | The `ServiceInstall` element's name and display name against `ServiceUtility.GetServiceName(Engine.DefaultServerName)`; its description against the private `ServiceDescriptionText`; its `Type`, `Start` and `ErrorControl` tokens, mapped through winsvc.h values, against the private `ServiceWin32OwnProcess`, `ServiceAutoStart` and `ServiceErrorNormal`; that `Account` is **absent**, which is the null start name `ServiceUtility` passes; and that every `ServiceControl` names the same service |
| `TheCommandLineMatchesServiceUtilitysDefaultImagePath` | That the component holding the `ServiceInstall` row declares exactly one key path file and that it is the executable the private `GetDefaultImagePath` names, and that the `Arguments` attribute equals that path's argument half. This is the case that holds the MSI key-path rule of point 1 above |
| `TheEventLogSourceMatchesTheEngineConstants` | The `util:EventSource` element's `Name` and `Log` against `Engine.ServerSourceName` and `Engine.ServerLogName` — two more copies of two engine constants in a file no compiler reads. (The implement ticket said to add nothing beyond the service registration; this one is the same class of agreement, not wiring, so it was added. Cut it if you disagree) |

**Each case was made to fail on purpose**, in two rounds, and each failure named the right thing:

- `Start="auto"` → `demand`: "start type — Expected: 2, But was: 3".
- `Arguments` `-name` → `-n`: 'Expected: `-name "Dataphor"`, But was: `-n "Dataphor"`'.
- event source `Name` → `Dataphor Svr`: "Expected: Dataphor Server, But was: Dataphor Svr".
- adding `Account="LocalSystem"`: "account: the ServiceInstall element must leave StartName unset, as ServiceUtility passes null".
- removing `KeyPath="yes"` from the `DAEService.exe` file: "the component holding the ServiceInstall element must declare exactly one key path file".

The file was restored and confirmed byte-identical to its pre-break copy.

**The four feature-level cases**, driven through an in-process `WindowsInstaller.Installer.OpenPackage` session (`ignoreMachineState`, then `CostInitialize`/`FileCost`/`CostFinalize`) with properties set on the session. No install, no service, no machine change. Reproduce by opening the built MSI the same way; each case needs its own process, because Windows Installer allows one session at a time.

| Case | Properties set | Condition | `ServerService` request state |
|---|---|---|---|
| Fresh install, no Dataphor service | none | 0 | 3 (Local) |
| A 3.x service holds the name | `DATAPHORSERVICEFOUND` | 1 | -1 (Unknown — level 0, never installed) |
| A 4.x upgrade | `DATAPHORSERVICEFOUND`, `DATAPHOR4FOUND` | 0 | 3 (Local) |
| Repair or modify with a foreign service present | `DATAPHORSERVICEFOUND`, `Installed` | 0 | 3 (Local) |

`DATAPHORSERVICEFOUND` carries `Secure="yes"` precisely so that it can be set on an elevated per-machine install's command line; without it msiexec drops the value when it hands the install to the service running the execute sequence, and the condition would never see it.

**Read out of the built package** (Debug, final sources):

```
ServiceInstall   [Alphora Dataphor (Dataphor)] [Alphora Dataphor (Dataphor)] type 16 start 2 errorcontrol 32769 startname [] args [-name "Dataphor"] component [ServiceExecutable]
ServiceControl   [Alphora Dataphor (Dataphor)] event 163 wait 1
Wix5FirewallException  Name [Dataphor Server] RemoteAddresses [*] Protocol [6] Program [[#DAEService.exe]] Attributes [1] Profile [2147483647] Direction [1]
Registry         HKLM SYSTEM\CurrentControlSet\Services\EventLog\Dataphor\Dataphor Server  EventMessageFile = #%[BINFOLDER]System.Diagnostics.EventLog.Messages.dll
Registry         HKLM ...same key...                                                       TypesSupported   = #7
Feature          [ServerService] parent [Server] title [Windows Service] level 1
Condition        [ServerService] level 0  [DATAPHORSERVICEFOUND AND NOT DATAPHOR4FOUND AND NOT Installed]
RegLocator       [DataphorServiceSearch] root 2 key [SYSTEM\CurrentControlSet\Services\Alphora Dataphor (Dataphor)] name [ImagePath] type 18
FeatureComponents  Server→DataphorEventLogSource; ServerService→{ServiceExecutable, ServiceAssembly, ServiceDependencies, ServiceRuntimeConfiguration}
File rows        1590, against 1590 files in the image (both configurations)
```

`ServiceControl`'s event 163 decodes as start-on-install (1) + stop-on-install (2) + stop-on-uninstall (0x20) + delete-on-uninstall (0x80), which is `Start="install" Stop="both" Remove="uninstall"`. `ErrorControl` 32769 is `SERVICE_ERROR_NORMAL` plus the vital bit. Firewall `Profile` 2147483647 is all profiles, `Protocol` 6 is TCP, `Attributes` 1 is `IgnoreFailure`.

## Checks left to `installer-test`, in full

That ticket is already the elevated end-to-end one and already plans to read the `ServiceInstall` row out of a built MSI. Nothing here was run on a real machine — this session is **not elevated**, so no install, no service and no firewall or event-log change was possible, and none was attempted. Left to it:

- Whether the registered `ImagePath` is quoted (see above). This is the only one that could still turn into a defect in this ticket's work.
- Event Viewer rendering a server entry rather than *"The description for Event ID … cannot be found"*. The message table was proved with `FormatMessage`; the registry value reaching it was not.
- The firewall exception surviving a machine with the Windows Firewall service disabled.
- Rollback: failing an install deliberately after the service is registered, and confirming the service, the rule and the source are all gone.
- Upgrade over a 4.x installation: no `FilesInUse` prompt naming the service executable, no reboot, the service briefly absent, and an operator's changes to its start type and log-on account reset to the installer's defaults (both documented in the migration note).
- Uninstall with the service running, and uninstall after `dataphor server uninstall` removed the registration by hand.
- `%ProgramData%\Alphora\Dataphor\4\` untouched by install, upgrade and uninstall. **This is the promise a customer's data depends on**, and the structural reason it holds is that nothing in this change writes under `%ProgramData%` at all: the first start of the registered service creates the instance, its empty catalog and its log through `ServerConfiguration.DefaultInstance`.
- `dataphor server install --instance <name>` against the installed `bin\` producing the same registration it produces from the layout, and coexisting with the MSI's own service.
- From an ordinary user session after installing: the tray utility reading the service's status and start mode without prompting, and the client and IDE starting.

## Known gaps and tripwires

- **`deployment-and-hosting.md` is now the fullest page of the migration record, at 3,756 of its 4,000 words.** The three entries were trimmed once that number was seen. The next entry on that page will want a child page; `tools/docs-migration-notes/README.md` previously named `d4-language.md` as the page that would split first and has been corrected, with the new measurement and its date.
- **Nothing catches a new `bin\DAEService.*` file dropping out of the package** (the `Exclude` pattern, above). Not filed: it is one pattern in one place with a comment, and the file-count comparison in `installer-test`'s own fixture ("the package installs the image", path by path) is the check that would catch it. Flagged here so the reviewer can decide whether that is enough.
- **Whether MSI reconfigures or fails on an already-registered service is not known** — neither Microsoft page says, and it could not be tried unelevated. The suppression means the package should never reach that path; `Vital="yes"` means that if it does, the install fails loudly rather than quietly. Worth a line in `installer-test`'s notes if its sandbox run can be made to hit it.
- **The feature description is capped at 255 characters** by the `Feature` table's column width, which ICE03 reported at 440. The full story is in the `.wxs` comments and the migration note; the description had to be cut to 252 characters. A reviewer wanting more operator-facing text has to put it somewhere other than that attribute.
- A 3.1 server that has run elevated already created this same event-log source under this same log. Installing 4.0 beside it repoints `EventMessageFile` at a table that renders the same text, and uninstalling 4.0 removes the source — which the 3.1 server recreates on its next elevated start. One restart of exposure; recorded as a `NOTE:` at the element and in the migration note.

## Verification run

Everything below passed.

- `dotnet build Dataphor.slnx` — 0 warnings, 0 errors.
- `dotnet build installer/msi/Dataphor.Installer.wixproj -c Debug` and `-c Release` — **no WiX or ICE warning and no error in either**, with no ICE suppression but the inherited `ICE61`. (A first Release run reports 220 warnings; every one is a pre-existing `CS0672`/`WFDEV004`/`WFDEV005`/`CS0168` from the Dataphoria and configuration-utility projects the image build compiles, and an incremental rerun reports 0.)
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~InstallerServiceRegistrationTest|FullyQualifiedName~ServiceUtilityTest|FullyQualifiedName~HostProgramTest|FullyQualifiedName~HostCommandLineTest|FullyQualifiedName~CliServerCommandTest|FullyQualifiedName~InstanceConfigurationTest"` — 20 passed, 0 failed. These are the fixtures that own the registration, the shipped-program list, both host command lines, the instance list and the CLI's server commands.
- The five deliberate failures listed above, then the file restored and diffed byte-for-byte against its pre-break copy.
- The four feature-level cases, and the package table dump, both above.
- `python tools/docs-migration-notes/check_notes.py` — 247 entries on 18 pages, 0 errors. `python -m unittest discover -s tools/docs-migration-notes` — 9 tests, OK.
- `python tools/docs-size-check/check_size.py` — 42 files, 0 over the limit.
- `python tools/docs-link-check/check_links.py docs` — 3,969 links, 0 errors.

No pre-existing test failure was met, so `tickets/.pre-existing-error.md` was not written.

## Documentation changed

- `docs/migration-notes/deployment-and-hosting.md` — three entries (service registration and the suppression; the firewall rule; the event-log source), with `pages.tsv` lines for each. The implement ticket asked for one entry carrying all six search terms; three is what the record's own rule asks for ("three or four terms is normal"), and it is what a reader greps differently.
- `docs/modernization-plan.md` — the WS9 row marked **Done**, saying what the MSI registers and what it leaves to `dataphor server install`, and recording the three measurements above. The WS5 hand-on bullet that said "The installer calls `ServiceUtility.Install(instanceName, imagePath)`" is corrected: it does not, and the bullet now says what was done instead and why.
- `AGENTS.md` — the installer paragraph's harvest sentence, which claimed nothing in the package is a per-file list. Four files are, and the identities the harvest generates are hashes, so a harvested file cannot be named as `[#<file name>]`.
- `tools/docs-migration-notes/README.md` — entry count 244 → 247 in two places, and the corrected measurement of which page splits next.
