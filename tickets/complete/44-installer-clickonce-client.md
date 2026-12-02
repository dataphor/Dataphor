description: The desktop client can again be published so that a user installs and updates it by opening a link, and the procedure for doing so is written down.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/clickonce/Publish-WindowsClient.ps1, installer/clickonce/README.md, docs/users-guide/deploying-the-windows-client.md, docs/users-guide/README.md, docs/migration-notes/deployment-and-hosting.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, AGENTS.md, src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj
----
# ClickOnce deployment of the Windows client — landed

A site publishes the Windows client once, to a web server or a file share, and each user installs and updates it from one link with no administrative rights. That is how existing sites deploy it, and it works again.

```powershell
dotnet tool install --global Microsoft.DotNet.Mage --version 10.0.0
.\installer\clickonce\Publish-WindowsClient.ps1 `
    -DeploymentUrl https://apps.example.com/dataphor-client -Version 4.0.0.1 -CertificateThumbprint <thumbprint>
```

The implement stage is commit `ticket(implement): installer-clickonce-client`. `installer/clickonce/README.md` is the maintainer's page — why a script, what the deployment looks like, six things to know before changing it, and the by-hand checklist with what it does and does not cover. [docs/users-guide/deploying-the-windows-client.md](../../docs/users-guide/deploying-the-windows-client.md) is the operator's page, section 4 of the user's guide.

## The two decisions

**Not a publish profile.** The plan's WS9 row said "`dotnet publish` with a ClickOnce profile", and that does not work with the SDK alone: measured 2026-12-01 on SDK 10.0.204, `Microsoft.NET.Sdk.Publish` ships publish protocols for the file system, MSDeploy, Kudu, ZipDeploy, OneDeploy and containers and none for ClickOnce — the ClickOnce targets for .NET desktop applications come with Visual Studio, which nothing else in this repository needs. So the deliverable is a script that calls `dotnet publish` for the payload and the `Microsoft.DotNet.Mage` global tool (10.0.0, the .NET port of `mage.exe`) for the two manifests and their signatures. The script's header names the condition for replacing it with a profile: an SDK that ships a ClickOnce publish protocol.

**Self-contained.** The client needs three shared frameworks — `Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App` and `Microsoft.AspNetCore.App`, the last because it can host a server in its own process — so a machine with only the .NET Desktop Runtime cannot start it, and requiring the ASP.NET Core runtime on every end-user desktop is what decision D10 took self-contained publishing to avoid for the server. Re-measured in review, in Release with `SatelliteResourceLanguages=en` and no `.pdb` files, counting the finished version folder: **self-contained 447 files and 224,832,572 bytes (214.4 MiB)** against **framework-dependent 61 files and 34.5 MiB**, which is 6.2× and a first-install cost, since ClickOnce updates are differential thereafter. `-FrameworkDependent` exists for a site that would rather install both runtimes itself.

## Two findings the work item had to settle

**The manifests must say `msil`, not the `amd64` the payload really is.** ClickOnce's entry point must be a managed assembly and a .NET apphost has no managed metadata, so the entry point is mage's own architecture-neutral `Launcher.exe` (`-AddLauncher`, which records the program to start in the launcher's `FILENAME` Win32 resource), and `System.Deployment`'s validator requires the entry point's architecture to match the manifest's. With `-Processor amd64` mage warns `MSB3187` and the install fails outright — *Cannot continue. The application is improperly formatted*, whose detail log says `ManifestSemanticValidation` / *Specified `<entryPoint>` is not valid*. Found by installing, not by reading: it is the one thing a plausible-looking script would get wrong.

**Partial trust is gone with no replacement.** `dotnet-mage` refuses `-TrustLevel` — *Setting trust level is not supported on .NET Core* — which closes the legacy project's `TargetZone` and `UseApplicationTrust`. A ClickOnce .NET application runs in full trust.

## Three behaviours in the script

**The version guard.** ClickOnce decides whether an update exists by comparing the deployment version and nothing else, so publishing two different payloads under one version produces a deployment that never updates. Re-running for a version already in the output is fine when the payload has not changed (the manifests are rewritten and nothing else); when it has, the script refuses and names the differing files. `-Force` is the deliberate override and warns. The comparison is a SHA-256 per file with `*.manifest` excluded, because a timestamped signature makes the manifest differ between two builds of the same files.

**Staging.** The whole deployment is built under `<output>\.staging` and moved into place last, so a failure anywhere leaves what is already published untouched rather than a half-written manifest set beside a mismatched payload. The version guard's refusal deletes the staging folder before throwing, because a refusal is an ordinary outcome and the payload is a fifth of a gigabyte.

**No default address and no default version.** The legacy project had an internal file server's name committed as a default and the assembly version is `4.0.0.0` in every build; those are the two mistakes `-DeploymentUrl` and `-Version` are mandatory to prevent.

## Review findings

The implement diff was read before the handoff was read, and the script was then run — six times, into a scratch output folder outside the repository — rather than only read. All of what follows was measured on this machine on 2026-12-01.

**Re-measured rather than taken from the handoff.** Both payload shapes (447 files / 224,832,572 bytes self-contained; 61 files / 34.5 MiB framework-dependent — the script's own closing line prints the same figures). The install image's file counts the new documentation page changed, by rebuilding it: **1,591 files total, `docs/` 586, `bin/` 480, `Libraries/` 524**, with the new page present in the image — so the figures this ticket edited into `AGENTS.md` and three plan rows are right. That the MSI needs no edit for a new page: `installer/msi/Files.wxs` harvests the image with WiX 5's `<Files>`, as its own comment says. The alias paths on the operator's page, against the code rather than the page: `AliasManager` asks `PathUtility` for `VersionModifier.MajorSpecific`, which is `…\Alphora\Dataphor\4\`, while the development environment's own settings are version-specific and so `…\Dataphor\4.0\` — the page's distinction between the two is correct. And, because every optional-argument branch in the script turns on `-ne ''`, that Windows PowerShell 5.1 initialises an unbound `[string]` parameter to the empty string and not to `$null` (it does; `$null -ne ''` would have inverted all five of those branches).

**Exercised as behaviour.** Argument validation: all four refusals fire before anything is built (a three-part version, both certificate options together, a missing certificate file, a blank address). A framework-dependent publish end to end, then all three arms of the version guard independently — an unchanged re-publish printing *already published with this payload; replacing its manifests only*; a planted file producing *It differs in 1 file: UpdateMarker.txt (removed)* with the published version left intact and the staging folder removed; and `-Force` warning and replacing. A self-contained publish for the measurement above. **Handoff gap 2 is closed:** `-CertificateFile` with `-CertificatePassword` was exercised against a throwaway self-signed certificate exported to a `.pfx` — both manifests signed, the password shown in the echo only as `<secret arguments omitted>`, the deployment manifest carrying a `<Signature>`, `<publisherIdentity name="CN=…">` and a real `publicKeyToken` where an unsigned one carries sixteen zeros. The certificate and the `.pfx` were deleted afterwards and the store is as it was. The manifests were read rather than trusted: every payload file is covered (445 `<file>` entries plus `Launcher.exe` as the one `dependentAssembly` plus the manifest itself = 447; 59 + 2 = 61 for the smaller shape), both payloads are flat with no `.pdb` and no satellite folders, the update is `<beforeApplicationStartup/>` as the page claims, and a UNC `-DeploymentUrl` is written into `<deploymentProvider>` with backslashes while an `https://` one is written with forward slashes.

**Fixed in this pass.** Five, all minor.

1. **The script's header disagreed with every other document about the payload size** — 444 files / 214.2 MiB and 58 / 34.4 against the 447 / 214.4 and 61 / 34.5 in `AGENTS.md`, the plan, the migration note and the operator's page. Both numbers were right for different quantities (the publish folder, and the finished version folder with `Launcher.exe`, the icon and the application manifest) and nothing said which. Re-measured both and the header now carries the version-folder figures and says so.
2. **`installer/clickonce/README.md` pointed at this ticket's `review/` file for the by-hand record** — a file this stage deletes, and one `tickets/.pruned-tickets.jsonl` eventually sweeps. The record is now an eight-item checklist in the README itself, which is also where `release-checklist-and-changelog` already sends a release engineer for the publish step, and where `tools/installer-test/README.md` keeps the same kind of thing for the MSI. Its closing paragraph now names both uncovered claims (a trusted certificate, and a web server) rather than one.
3. **The `msil` tripwire was not tagged `NOTE:`**, so it was not greppable with the eleven other `NOTE:` comments in `installer/`. Tagged, and it now states the trip condition — publishing the client for more than one architecture — rather than only the cost.
4. **Nothing records which `dotnet-mage` version produced a deployment** (the handoff's gap 8). A `NOTE:` at the tool check says why it matters (mage writes its own `Launcher.exe` into the payload, so a different version changes the payload the version guard compares) and why there is no cheap check: the tool has no version switch and prints no version banner, so the only source is parsing `dotnet tool list --global`, which says nothing about a tool installed from a local manifest.
5. **The operator's page told a site to copy "everything in the output folder"** without saying that a failed run leaves a `.staging` folder there, which is a fifth of a gigabyte and not part of the deployment. One clause added.

**Recorded as tripwires, not tickets.** The `msil` architecture gate (item 3 above, at `$Processor` in the script); the mage version (item 4, at the tool check); and `dotnet-mage -Verify` answering *Internal error … Object reference not set to an instance of an object.* for a manifest it signed itself, which stays in the README's list, now tagged, with what to read in the manifest instead — nothing here calls `-Verify` and the tool is not ours to fix.

**No tickets filed, and the reason.** The six behavioural gaps left open are all environmental rather than defects: a certificate a machine actually trusts, `-TimestampUrl` (exercising it means a request to an external timestamp authority, which a review should not make on its own), a real web server and its MIME types, `.deploy` mapping as a *first* install rather than as an update, "updates are differential" in bytes, and an in-process alias under the *default* instance configuration. Each is named in the README beside the checklist, which is where a person who can close one will be standing. None of them names a code site to change, so none of them is a ticket under *Root cause, not symptom*.

**No test added, and the reason.** The script has three branching behaviours worth pinning — the version guard, the URL-versus-UNC address join, and the payload difference — but they are functions inside a script rather than a module, this repository has no PowerShell test framework and PSScriptAnalyzer is not installed on this machine, and the behaviour that matters (a deployment installing and running on a user's machine) is not reachable from a test process. The project's precedent is the same: `tools/installer-test/Test-Installer.ps1`, 1,043 lines, has no unit tests and is validated by a parse check, its own `-Validate` mode and a by-hand run. So this review did what that one did — `[Parser]::ParseFile`, 0 errors — and exercised all three of those branches by running them. The client itself stays covered by `WindowsClientSmokeTest` and the by-hand element checklist.

**What was run.** Build first, then one ring wider than the implement stage's set, which is narrow because the diff is one new script, two new documentation pages and comment-only edits to one `.csproj`.

| Command | Result |
|---|---|
| `dotnet build Dataphor.slnx` | 0 errors, 204 warnings |
| `dotnet test tests/UI.Tests --no-build` | 216 passed |
| `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~HostProgramTest"` | 4 passed |
| `dotnet build installer/image/InstallImage.csproj -c Release` | 0 errors; 1,591 files, the counts above |
| `python tools/docs-size-check/check_size.py` | 42 files, 0 over |
| `python tools/docs-link-check/check_links.py docs` | 3,983 links, 0 errors |
| `python tools/docs-link-check/check_links.py artifacts/image/release/docs` | 3,593 links, 0 errors (the installer workflow's closure check) |
| `python tools/docs-migration-notes/check_notes.py` | 247 entries, 0 errors |
| `python -m unittest discover -s tools/docs-migration-notes` | 9 tests, OK |

`UI.Tests` and `HostProgramTest` cover the client project the diff edits; the image build is what the new documentation page changes. The MSI and `InstallerPackageTest` were **not** re-run: the diff touches neither, the file count they assert was confirmed from the image directly, and `.github/workflows/installer.yml` runs them on the push. No pre-existing failure was seen, so `tickets/.pre-existing-error.md` was not written.

**What this review did to the machine.** Nothing that outlives it. The publishes went to a scratch folder outside the repository and were deleted; the throwaway certificate and its `.pfx` were deleted; no ClickOnce deployment was installed, so none had to be removed. The global `Microsoft.DotNet.Mage` 10.0.0 tool the implement stage left installed is still installed, deliberately — the script needs it and the README documents installing it.
