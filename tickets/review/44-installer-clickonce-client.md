description: The desktop client can again be published so that a user installs and updates it by opening a link, and the procedure for doing so is written down.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/clickonce/Publish-WindowsClient.ps1, installer/clickonce/README.md, docs/users-guide/deploying-the-windows-client.md, docs/users-guide/README.md, docs/migration-notes/deployment-and-hosting.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, AGENTS.md, src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj
difficulty: medium
----
# ClickOnce deployment of the Windows client — implemented

A site publishes the Windows client once, to a web server or a file share, and each user installs and updates it from one link with no administrative rights. That is what existing sites do today and it works again.

```powershell
dotnet tool install --global Microsoft.DotNet.Mage --version 10.0.0
.\installer\clickonce\Publish-WindowsClient.ps1 `
    -DeploymentUrl https://apps.example.com/dataphor-client -Version 4.0.0.1 -CertificateThumbprint <thumbprint>
```

## The two decisions, both measured

**Not a publish profile.** The plan's WS9 row says "`dotnet publish` with a ClickOnce profile" and that does not work with the SDK alone. Measured 2026-12-01 on SDK 10.0.204: `Microsoft.NET.Sdk.Publish` ships publish protocols for the file system, MSDeploy, Kudu, ZipDeploy, OneDeploy and containers and none for ClickOnce — the ClickOnce targets for .NET desktop applications come with Visual Studio, which nothing else in this repository needs. So the deliverable is a script that calls `dotnet publish` for the payload and `dotnet-mage` for the manifests. `Microsoft.DotNet.Mage` **10.0.0** is the exact version used (the package's versions on nuget.org are 5.0.0 through 10.0.0). The script's header states the condition for replacing it: an SDK that ships a ClickOnce publish protocol.

**Self-contained.** The client needs three shared frameworks — `Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App` and `Microsoft.AspNetCore.App`, the last because it can host a server in its own process — so a machine with only the .NET Desktop Runtime cannot start it, and requiring the ASP.NET Core runtime on every end-user desktop is what decision D10 took self-contained publishing to avoid for the server. Measured in Release with `SatelliteResourceLanguages=en` and no `.pdb` files, counting the whole version folder (payload + `Launcher.exe` + the icon + the application manifest):

| Payload | Files | Bytes | |
|---|---|---|---|
| Self-contained (default) | 447 | 224,832,572 | 214.4 MiB |
| Framework-dependent (`-FrameworkDependent`) | 61 | 36,143,870 | 34.5 MiB |

6.2×, which a first install pays once — ClickOnce updates are differential thereafter. Self-contained did **not** fail, so the ticket's fallback was not needed; `-FrameworkDependent` exists for a site that would rather install both runtimes itself.

## Two findings the work item had to settle

**The manifests must say `msil`, not the `amd64` the payload really is.** ClickOnce's entry point must be a managed assembly and a .NET apphost has no managed metadata, so the entry point is mage's own architecture-neutral `Launcher.exe` (`-AddLauncher`, which records the program to start in the launcher's `FILENAME` Win32 resource). `System.Deployment`'s validator requires the entry point's architecture to match the manifest's. With `-Processor amd64` mage warns `MSB3187` and the install fails outright: *Cannot continue. The application is improperly formatted*, whose detail log says `ManifestSemanticValidation` / *Specified `<entryPoint>` is not valid*. This was found by installing, not by reading — it is the one thing in the item that a plausible-looking script would get wrong. The cost of `msil` is that ClickOnce will not refuse an install on a machine the payload cannot run on; `msil` means "any", which today means a 32-bit Windows, of which there is no current edition.

**Partial trust is gone with no replacement.** `dotnet-mage` refuses `-TrustLevel` outright — *Setting trust level is not supported on .NET Core* — which closes the legacy project's `TargetZone` and `UseApplicationTrust`. A ClickOnce .NET application runs in full trust.

The launcher is pointed at `WindowsClient.exe` and not `WindowsClient.dll` deliberately: given a `.dll` it looks for a `dotnet` host on the machine, which a self-contained payload must not need.

## What to look at

- **`installer/clickonce/Publish-WindowsClient.ps1`** (new) — the whole item. Windows PowerShell 5.1, like `tools/installer-test/Test-Installer.ps1`. Five steps: check the arguments and the tools; publish into a staging folder and drop the `.pdb` files; write and sign the application manifest; write and sign the deployment manifest; move the result into place. `Get-Help … -Full` documents every parameter.
- **`installer/clickonce/README.md`** (new) — the maintainer's page: why a script, what the deployment looks like, and six things to know before changing it.
- **`docs/users-guide/deploying-the-windows-client.md`** (new, 2,459 words) — the operator's page, linked from `docs/users-guide/README.md` as section 4.
- **`docs/migration-notes/deployment-and-hosting.md`** — the `planned` ClickOnce entry is now `done` and says what actually happened. `tools/docs-migration-notes/pages.tsv` carries the entry's new content hash.
- **`docs/modernization-plan.md`** — the WS9 row is **Done** with the decisions, the sizes and what was verified; the Q3 target-list row and the WS9 target bullet say "a script, not a profile, because the SDK has no such protocol".
- **`AGENTS.md`** — the `installer/` layout row gains `clickonce/`, and a **ClickOnce** paragraph sits beside **Install image** and **The installer**.
- **`src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj`** — comments only. The one that promised "installer-clickonce-client builds that profile" was wrong the moment this landed; it now says where the deployment is produced and why there is no profile for a property to belong to. The CoreWCF comment's "where it has to appear in a prerequisite list" is now the answer: nowhere, because the payload is self-contained.

## Three behaviours in the script worth reviewing as behaviours

**The version guard.** ClickOnce decides whether an update exists by comparing the deployment version and nothing else, so publishing two different payloads under one version produces a deployment that never updates. Re-running for a version already in the output is fine when the payload has not changed (the manifests are rewritten and nothing else); when it has, the script refuses and names the differing files. `-Force` is the deliberate override and warns. The comparison is a SHA-256 per file with `*.manifest` excluded, because a timestamped signature makes the manifest differ between two builds of the same files.

**Staging.** The whole deployment is built under `<output>\.staging` and moved into place in the last step, so a failure anywhere — a build error, an unreadable certificate, a failed signing step — leaves what is already published untouched rather than a half-written manifest set beside a mismatched payload. The one exception is deliberate: the version guard's refusal deletes the staging folder before throwing, because a refusal is an ordinary outcome and the payload is a fifth of a gigabyte.

**No default address and no default version.** `-DeploymentUrl` and `-Version` are both mandatory. The legacy project had an internal file server's name committed to it as a default and the assembly version is `4.0.0.0` in every build, which are the two mistakes those two parameters exist to prevent.

## Use cases for testing and validation

Everything below was done by hand on the development machine, unelevated, with the deployment installed from a **local folder** (a `file://`-resolved address, which is a valid ClickOnce deployment and needs no web server). The machine was left as it was found — see *What this run did to the machine* at the end.

**1. A self-contained deployment installs and the client works.** Published 4.0.0.1, copied to `C:\…\WindowsClientTest`, opened `WindowsClient.application`. The install prompt reads *Publisher cannot be verified. Are you sure you want to install this application?* with Name `Dataphor Windows Client`, From the folder and Publisher `Unknown Publisher` (the deployment was unsigned). After Install: a Start-menu entry at `%AppData%\…\Programs\Alphora\Dataphor Windows Client.appref-ms`, an Add/Remove Programs entry *Dataphor Windows Client* 4.0.0.1 publisher Alphora, the files in `%LocalAppData%\Apps\2.0\…`, and the client's connect form on screen. **No elevation prompt at any point** (the session was verified non-elevated). Started from the Start-menu entry, the client connected over the network to a server on `127.0.0.1:18061` carrying the `Frontend` library and an application whose start document is a derived browse form, opened **Browse ClickOnceCustomer** with the four triggers derivation puts on a browse page, and its Edit trigger opened **Edit ClickOnceCustomer** showing `ID = 1`, `Name = Joe` — the row a separate session had inserted. That is the only thing that proves the payload is complete.

**2. An update reaches an installed client.** Published 4.0.0.2 with **one changed file** (`UpdateMarker.txt` added to the payload, the two manifests regenerated with the same two mage commands the script runs — the script has no knob for changing a payload file and inventing one for a test would be the wrong kind of code). Restarting the installed client showed *A new version of Dataphor Windows Client is available. Do you want to download it now?* with OK and Skip; on OK the client restarted from a **new** store folder, `UpdateMarker.txt` was in it, Add/Remove Programs read 4.0.0.2, and the client connected and opened the forms again. **An update is offered with a prompt, before the client starts** — not on a timer and not while the user is working.

**3. The version guard refuses a changed payload.** Re-running the script for 4.0.0.2 against the output that held the planted file: *Version 4.0.0.2 is already published … It differs in 1 file: UpdateMarker.txt (removed).* The published version was left intact and the staging folder removed. Re-running for a version whose payload is unchanged prints *already published with this payload; replacing its manifests only*. `-Force` over a 388-file difference warns and replaces.

**4. Framework-dependent and `.deploy` mapping.** Published 4.0.0.3 with `-FrameworkDependent -MapFileExtensions`: 61 files, every one named `<name>.deploy` except `WindowsClient.exe.manifest`. The installed client took it as an update, ClickOnce stripped the `.deploy` extensions in the store (0 files named `*.deploy` there), and the client ran and connected. Note this was tested as an **update**, not as a first install.

**5. Rollback and uninstall.** Add/Remove Programs' maintenance dialog offers *Restore the application to its previous state* and *Remove the application from this computer*. Both work: the restore rolled 4.0.0.3 back to 4.0.0.2 (*Application Restored*), and the remove left no Add/Remove Programs entry, no Start-menu folder and no `WindowsClient.exe` anywhere in the ClickOnce store.

**6. Signing.** A throwaway self-signed code-signing certificate in `Cert:\CurrentUser\My`, passed as `-CertificateThumbprint`: both manifests were signed (`WindowsClient.exe.manifest successfully signed`, `WindowsClient.application successfully signed`), the deployment manifest gained a `<Signature>` element and `<publisherIdentity name="CN=…">`, and its `assemblyIdentity` gained a real `publicKeyToken` (`d4a4cccd65611f90`) where an unsigned one carries sixteen zeros — which is the concrete form of "changing the certificate orphans existing installations". A signed deployment **installs**: published to a local folder, installed, the client started. The certificate was deleted afterwards.

**7. A non-embedded in-process alias from a ClickOnce installation.** It works, and it binds a port in the client's own process: `Get-NetTCPConnection -OwningProcess <client>` showed the client listening on 18071, and a `dataphor d4 eval` from outside reached the server inside the client. **Windows prompts for the firewall** the first time — *Windows Defender Firewall has blocked some features of Alphora Dataphor - Frontend Windows Client Executable* — naming the client's path **inside the ClickOnce store**, which changes with every update, so the prompt returns after each new version. The client opened its application's derived browse form against the in-process server. Two caveats on this one: the instance was pre-registered with a library directory pointing at a copy of the runtime layout's `Libraries`, because a ClickOnce payload carries none; and against a *fresh* catalog the run ends at `CompilerException` *Unknown identifier "Applications"*, which is a catalog with no `Frontend` library registered rather than anything about ClickOnce.

**8. A 3.x client's settings are not inherited.** The machine has `%AppData%\Alphora\Dataphor\3\Aliases.config` and `%ProgramData%\Alphora\Dataphor\3\Aliases.config`; the 4.0 client started with an **empty** alias list and the `4` folder empty, which is the versioned-settings move the migration notes already record. The user's guide page says to copy that one file. The client also writes `%ProgramData%\Alphora\Dataphor\4\Aliases.config` (an empty list where it has nothing machine-wide to save), unelevated and successfully — the ticket asked whether the first run tries to write `%ProgramData%`, and it does, harmlessly; the page says so.

**9. The payload is the reference closure.** Nothing is listed by hand: `dotnet publish` produces the file set and mage generates the manifest by reading the folder. Checked by comparing the published file list with `artifacts/bin/Frontend.Client.Windows.Executable/release_win-x64` and by the two payload shapes above differing by exactly the runtime (388 files).

## Tests

**No automated test, and none was added.** Under this project's testing rule there is nothing here with branching logic to pin: the deployment is produced by two documented tools, and the behaviour that matters — a published deployment installing and running on a user's machine — is not reachable from a test process. The client itself is covered by `WindowsClientSmokeTest` and by `ui-windows-client-runs`' by-hand element checklist, neither of which this repeats.

What was run:

| Command | Result |
|---|---|
| `dotnet build Dataphor.slnx` (Debug) | 0 errors |
| `dotnet build Dataphor.slnx -c Release` | 0 errors |
| `dotnet test tests/UI.Tests --no-build` | 216 passed, 0 failed |
| `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~HostProgramTest"` | 4 passed |
| `dotnet build installer/image/InstallImage.csproj -c Release` | 0 errors |
| `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release` | 0 errors |
| `DATAPHOR_TEST_MSI=<absolute path> dotnet test tests/DAE.Server.Tests -c Release --no-build --filter InstallerPackageTest` | 8 passed |
| `python tools/docs-size-check/check_size.py` | 42 files, 0 over |
| `python tools/docs-link-check/check_links.py docs` | 3,983 links, 0 errors |
| `python tools/docs-link-check/check_links.py artifacts/image/release/docs` | 3,593 links, 0 errors (the installer workflow's closure check) |
| `python tools/docs-migration-notes/check_notes.py` | 247 entries, 0 errors |
| `python -m unittest discover -s tools/docs-migration-notes` | 9 tests, OK |

`UI.Tests` and `HostProgramTest` because the client project was edited (comments only). The image and the MSI because the new user's-guide page **ships in the install image**, which changed its counted file set: re-measured 2026-12-01 at **1,591 files, 230.4 MiB** (`bin/` 480 and 217.3 MiB, `Libraries/` 524 and 10.0 MiB, `docs/` 586 and 3.1 MiB) and the MSI at 81,726,663 bytes, still 78 MiB. The figures in `AGENTS.md` and in the plan's `installer-publish-profiles`, `installer-msi` and `installer-test` rows are updated from 1,590/585 to 1,591/586; `InstallerPackageTest` derives the count rather than hard-coding it, so nothing in code needed changing. `DATAPHOR_TEST_MSI` must be an **absolute** path — a relative one fails the fixture rather than skipping it, which is the fixture's documented behaviour and not a defect.

No pre-existing test failure was seen, so `tickets/.pre-existing-error.md` was not written.

## Known gaps the reviewer should weigh

1. **A certificate a machine actually trusts was never used.** A self-signed certificate produces a working signature and *the same* `Unknown Publisher` prompt as no certificate at all. So "with a real code-signing certificate the user sees the publisher's name" is the one claim on the operator's page taken from Microsoft's documentation rather than measured here. The page now says plainly that a self-signed certificate buys nothing.
2. **`-CertificateFile` with `-CertificatePassword` was not exercised** — only `-CertificateThumbprint`. That leaves the `SecureString`-to-plain-text conversion and the secret-hiding in `Invoke-Tool`'s echo untested. Both are short and readable, but they are untested code.
3. **`-TimestampUrl` was not exercised.**
4. **No web server was involved.** The install and both updates came from a local folder; the UNC form of `-DeploymentUrl` was checked only as far as the address the script writes into the deployment manifest (`\\fileserver\apps\…\WindowsClient.application`, the right shape). The MIME-type advice on the operator's page is therefore documentation, not measurement.
5. **`.deploy` mapping was tested as an update, not as a first install.**
6. **"Updates are differential" was not measured in bytes.** It is ClickOnce's documented behaviour and consistent with how quickly the one-changed-file update completed, but no transfer was counted.
7. **The in-process alias was tested with a pre-registered instance.** What a ClickOnce client does with the *default* instance configuration — whose library directory is the installation folder, which in a ClickOnce store holds no `Libraries` — was not exercised. The page's conclusion ("an in-process alias is for a machine that also has the full product installed") follows from the payload carrying no libraries, which is certain, rather than from that run.
8. **The script produces its own `Launcher.exe` from whatever mage version is installed.** A different tool version would put a different launcher in the payload, which changes the payload for the version guard's purposes. The README records 10.0.0 as the version used; nothing enforces it.

## Recorded as tripwires, not tickets

- **`dotnet-mage -Verify` is broken in 10.0.0**: it answers *Internal error … Object reference not set to an instance of an object.* for a manifest it signed itself. Parked in `installer/clickonce/README.md`'s list, with what to read in the manifest instead. Not a ticket: nothing in this repository calls `-Verify`, and the tool is not ours to fix.
- **`msil` in the manifests means ClickOnce will not refuse the install on an architecture the payload cannot run on.** Fine now (there is no current 32-bit Windows edition, and an ARM64 Windows emulates x64); it becomes work if the client is ever published for more than one architecture, when a launcher per architecture would be needed. Parked at `$Processor` in the script.

## What this run did to the machine, and what it left

Everything was undone except two things, both named here so the next person is not surprised:

- **The global tool `Microsoft.DotNet.Mage` 10.0.0 is installed** (`dotnet tool list --global`). Left deliberately: the script needs it and the README documents installing it.
- **Two Windows Firewall *Block* rules** were created by dismissing the firewall prompts with Cancel: one naming `artifacts\layout\release\bin\dataphor.exe` (the test server) and one named `windowsclient.exe` naming a ClickOnce store path that no longer exists. **Removing them needs an elevated session**, which this run deliberately did not take. They match nothing that runs today, and this machine already carried several such rules from earlier by-hand runs (`daeserver.exe`, the test harness, `testhost.exe`).

Undone: the ClickOnce installation (removed through its own maintenance dialog), the throwaway certificate, the test deployment folders, the per-user and machine-wide `Aliases.config` files under `…\Dataphor\4\` (neither existed before), the `ClickOnceInProcess` instance registration and its instance folder under `%ProgramData%\Alphora\Dataphor\4\Instances\` (the file did not exist before and the folder is empty again), the test server process, and `artifacts/clickonce`. `%ProgramData%\Alphora\Dataphor\4` is back to the single empty `Instances` folder it held before.

## Review suggestions

- Read the script against `installer/image/InstallImage.csproj`'s publish properties: the two must agree about `SatelliteResourceLanguages` and `.pdb` files, and they do, but only by both having been told the same thing.
- Decide whether gap 2 (`-CertificateFile`) is worth exercising with a `.pfx` exported from a throwaway self-signed certificate. It is cheap and it is the only untested code path in the script.
- The operator page's MIME-type section is the part most likely to be wrong in a way a site would hit first; it is written from Microsoft's ClickOnce documentation and not from a server.
