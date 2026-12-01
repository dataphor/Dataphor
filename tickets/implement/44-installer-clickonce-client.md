description: Keep the way existing sites deploy the desktop client to their users working: publish it so that a user installs and updates it by opening a link, and write down the procedure for doing so.
prereq: installer-publish-profiles
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/clickonce/Publish-WindowsClient.ps1, installer/clickonce/README.md, src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj, docs/users-guide/deploying-the-windows-client.md, docs/users-guide/README.md, docs/migration-notes/deployment-and-hosting.md, docs/modernization-plan.md
difficulty: medium
----
# ClickOnce deployment of the Windows client

Q3 of the plan: the Windows client is the client, and ClickOnce is how existing sites put it on users' machines. The plan's target list says the client *"can also be published for ClickOnce deployment, as existing sites deploy it today"*, and `docs/migration-notes/deployment-and-hosting.md` already carries a `planned` entry saying the deployment moves to the .NET publishing tools. This item makes it real and flips that entry to `done`.

`ui-windows-client-port` deleted the legacy ClickOnce settings rather than carrying them over - the partial-trust properties (`TargetZone`, `UseApplicationTrust`), the manifest-signing properties and a hand-written fourteen-entry `PublishFile` list, all of which were 2015-era settings with no .NET equivalent. The comment it left in `Frontend.Client.Windows.Executable.csproj` says this item "builds that profile from this project's real reference closure", which is what a `dotnet publish` of the project gives for free.

## How it is published, and why not the obvious way

The plan's Q3 row says "`dotnet publish` with a ClickOnce profile". **That does not work with the .NET SDK alone**: measured 2026-12-01 on SDK 10.0.204, `Microsoft.NET.Sdk.Publish` ships publish protocols for the file system, MSDeploy, Kudu, ZipDeploy, OneDeploy and containers, and nothing for ClickOnce - the ClickOnce targets for .NET desktop apps come with Visual Studio. Building the deployment that way would make this repository need Visual Studio installed, which nothing else in it does.

So: **`dotnet publish` into a folder, then `Microsoft.DotNet.Mage` over that folder to write the manifests.** That tool is the .NET port of `mage.exe`, is on nuget.org at `10.0.0` (`dotnet package search Microsoft.DotNet.Mage --exact-match`, 2026-12-01, versions 5.0.0 through 10.0.0), installs as a global tool and runs on the .NET 10 SDK with no Visual Studio. It generates the application manifest from the published folder - so the payload is the project's real reference closure, with nothing to keep in step by hand - and the deployment manifest that the `.application` link points at, and it signs both.

The deliverable is therefore a script, not an MSBuild publish profile: `installer/clickonce/Publish-WindowsClient.ps1`, taking the deployment URL, the version, and optionally a signing certificate, and producing a folder a site copies to its web server or file share. A profile would be the better shape if the SDK supported the protocol; it does not, and a script that calls two documented commands is honest about that. Say so in the script's header comment, and name the condition under which it should be replaced: a future SDK that ships a ClickOnce publish protocol.

## Self-contained, and the prerequisite that disappears

**Publish the ClickOnce payload self-contained for `win-x64`.**

The alternative - framework-dependent - is what makes this decision worth writing down. The client needs **three** shared frameworks, not one: `WindowsClient.runtimeconfig.json` names `Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App` and `Microsoft.AspNetCore.App`, the last because the client can host a server in process for a non-embedded in-process alias and the server assembly carries an ASP.NET Core framework reference (`ui-client-layering`'s correction, and the project's own comment). A user with only the .NET Desktop Runtime installed cannot start it. ClickOnce can require prerequisites, but requiring the ASP.NET Core runtime on every end-user desktop to run a forms client is a deployment problem a site has to solve once per machine, and it is exactly the problem decision D10 took self-contained publishing to avoid for the server.

The cost is payload size, and it should be measured rather than guessed. Two figures already exist to compare against: the framework-dependent Debug output of this project is 89 files and 67,097,674 bytes (measured by `ui-windows-client-port`), of which Roslyn's run-time script compiler is 42 files and 26,079,504 bytes - 24.87 MiB - with 39 localized resource assemblies accounting for 10.50 MiB of that (`ui-scriptaction-roslyn`, re-measured on review). Apply the same `SatelliteResourceLanguages=en` that `installer-publish-profiles` applies to the install image, for the same reason, and report both the self-contained and the framework-dependent Release payload sizes in the handoff so that a site choosing between them has the numbers.

ClickOnce updates are differential after the first install, so the size is a first-install cost and a per-changed-file cost thereafter.

If self-contained ClickOnce turns out not to work with this toolset - the manifest generator mishandling the runtime files, or the installed application failing to launch - fall back to framework-dependent with both runtimes listed as prerequisites, and say in the handoff and in the document what failed. Do not leave the choice to the reader.

## Signing

The repository ships **no certificate** and must not: it is public. The script takes a certificate file or a store thumbprint and signs the manifests with it; without one it produces unsigned manifests, which ClickOnce will install but with a less reassuring prompt and no publisher name. The document says plainly that a site signs with its own code-signing certificate, that the certificate's identity is what a user sees, and that changing the certificate between releases makes existing installations refuse to update - which is the trap worth warning about. `release-checklist-and-changelog` carries the signing step in the release procedure.

## The document

A new page, `docs/users-guide/deploying-the-windows-client.md`, linked from `docs/users-guide/README.md`. It is an operator's page, not a developer's, and it covers:

- what a ClickOnce deployment of the client is and what the user ends up with;
- running the publish script: the deployment URL, the version, the certificate;
- what to copy where, and the one web-server detail that bites (the MIME types for `.application` and `.deploy`, if `.deploy` extensions are used);
- how an update reaches an installed client, and how long it takes to be noticed;
- that an installation made by the 3.x deployment **will not update itself to 4.0**: the migration note already says so, and the page says what to do instead - deploy 4.0 to a new URL and let users install it, the old one staying until it is retired;
- the certificate warnings above;
- that the client needs no .NET installed if the payload is self-contained, and exactly which runtimes it needs if a site chooses otherwise.

## Edge cases & interactions

- **An installed 3.x ClickOnce client on the same machine.** It must keep working while a 4.0 one is installed, which is the same side-by-side promise the MSI makes. The two have different deployment identities, so this should hold; check that the 4.0 client's own settings folder is the versioned one (`%AppData%\Alphora\Dataphor\4\`) and that it does not read the 3.x `Aliases.config` - there is already a `planned` migration-note entry for the settings-folder move, and this is the deployment that makes a user meet it. An operator losing their saved connection aliases on upgrade is the first thing a site will report; say in the document how to copy them.
- **A user with no administrative rights.** The whole point of ClickOnce. Verify the install and the first run from an ordinary account, with no elevation prompt - and note that an alias that is not in-process needs nothing elevated, while the client's own first run must not try to write `%ProgramData%`.
- **A non-embedded in-process alias from a ClickOnce installation.** That shape hosts a full server with network endpoints inside the client's process, so it binds a port and may meet the firewall. It is the configuration the IDE creates on first run and the reason the ASP.NET Core framework is in the payload at all. Try it once from the installed client and say what happened; if Windows prompts for the firewall, the document says so.
- **The payload and the reference closure.** Nothing may be listed by hand. Check that by adding a reference-closure change artificially - or simply by comparing the published file list with the project's `artifacts/bin` output - and confirming the manifest follows.
- **Version numbers.** ClickOnce decides whether an update exists by comparing the deployment version. With `DataphorBuildNumber` unset every build is `4.0.0.0`, so the script must take the version explicitly and refuse to publish two different payloads under one version rather than producing a deployment that never updates.
- **A deployment URL that moves.** Changing the install URL orphans existing installations. The document says it; the script should refuse a missing URL rather than defaulting to something local, which is how the legacy project ended up with an internal file server's name committed to it.
- **Running the script twice.** It must be safe to re-run into the same output folder for the same version, and must not leave a half-written manifest set if signing fails.

## How it is verified

- The script publishes, and the payload runs: install the produced deployment from a **local folder or file share** (no web server needed - a `file://` or UNC install URL is a valid ClickOnce deployment and is what a test should use), start the client from the Start menu, connect to a server, open a form. Record what was done, because this is the only thing that proves the payload is complete.
- Publish a second version with one changed file and confirm an installed client picks up the update.
- Report both payload sizes (self-contained and framework-dependent, Release, with `SatelliteResourceLanguages=en`) and the file counts.
- No new automated test. There is nothing here with branching logic to pin: the payload is produced by two documented tools, and the behaviour that matters - a published deployment installing and running - is not reachable from a test process. The user-interface smoke work already covers the client itself, and `ui-windows-client-runs` produced the by-hand element checklist this does not need to repeat. Say in the handoff which of the checks above were run and which were not.
- `dotnet build Dataphor.slnx` clean; if the client project is edited at all, run `tests/UI.Tests` (it is the fixture set that covers that project) and `HostProgramTest`.

## TODO

- Write `installer/clickonce/Publish-WindowsClient.ps1` and its `README.md`: the publish, the two `dotnet-mage` calls, the parameters, the version guard, the signing options, and a header comment saying why this is a script rather than a publish profile.
- Install `Microsoft.DotNet.Mage` as a global tool and record the exact version used.
- Publish self-contained; install from a local folder; run the client; connect; open a form; publish an update and take it. If self-contained fails, fall back as described and record what failed.
- Measure and report both payload sizes.
- Write `docs/users-guide/deploying-the-windows-client.md` and link it from `docs/users-guide/README.md`; check the links with the docs link checker.
- Flip the `planned` ClickOnce entry in `docs/migration-notes/deployment-and-hosting.md` to `done` and make it say what actually happened: the deployment is published with `dotnet publish` plus `dotnet-mage` and not from Visual Studio, the payload is self-contained so no runtime prerequisite is needed, a 3.x installation will not update itself across the change, and a site signs with its own certificate. Keep a `Look for` cell naming what a site would have: `.application`, `mage`, `WindowsClient.exe`, `PublishUrl`, `InstallUrl`. Then `python tools/docs-migration-notes/check_notes.py`.
- Mark the `installer-clickonce-client` row of the WS9 table **Done** with the decision, the measured sizes and what was verified by hand.
