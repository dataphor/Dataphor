# ClickOnce deployment of the Windows client

`Publish-WindowsClient.ps1` produces a **ClickOnce deployment** of the Dataphor Windows client: a folder that a site copies to a web server or a file share, from which a user installs the client by opening one link and picks up every later release from the same link. It is the third thing in `installer/`, beside `image/` (the install image) and `msi/` (the MSI), and it is the only one of the three that installs **per user, with no administrative rights**.

The operator-facing procedure - what to copy where, what a user sees, how an update reaches them, and the certificate rules - is [docs/users-guide/deploying-the-windows-client.md](../../docs/users-guide/deploying-the-windows-client.md). This file is for whoever changes the script.

```powershell
dotnet tool install --global Microsoft.DotNet.Mage --version 10.0.0
.\Publish-WindowsClient.ps1 -DeploymentUrl https://apps.example.com/dataphor-client -Version 4.0.0.1
```

`Get-Help .\Publish-WindowsClient.ps1 -Full` lists every parameter. The default output folder is `artifacts\clickonce\<configuration>`.

## Why a script and not an MSBuild publish profile

The plan's WS9 row says "`dotnet publish` with a ClickOnce profile". **That does not work with the .NET SDK alone.** Measured 2026-12-01 on SDK 10.0.204: `Microsoft.NET.Sdk.Publish` ships publish protocols for the file system, MSDeploy, Kudu, ZipDeploy, OneDeploy and containers, and none for ClickOnce. The ClickOnce targets for .NET desktop applications come with Visual Studio, and nothing else in this repository needs Visual Studio installed.

So the deployment is assembled by calling two documented tools in order:

1. **`dotnet publish`** produces the payload - the client and everything it needs - into `Application Files\WindowsClient_<version>\`.
2. **`dotnet-mage`** writes the two ClickOnce manifests over that folder and signs them. It is the .NET port of `mage.exe`, from [dotnet/deployment-tools](https://github.com/dotnet/deployment-tools), on nuget.org as `Microsoft.DotNet.Mage`; **10.0.0** is the version this was built and tested with. It installs as a global tool, runs on the .NET 10 SDK and needs no Visual Studio.

**Replace the script with a publish profile if a later .NET SDK ships a ClickOnce publish protocol of its own.** Nothing about the deployment it produces would have to change; the script would become two properties and a target.

## What the deployment looks like

```
artifacts\clickonce\release\
  WindowsClient.application                 the deployment manifest: the link a user opens
  Application Files\
    WindowsClient_4_0_0_1\
      WindowsClient.exe.manifest            the application manifest: every payload file, with its hash
      Launcher.exe                          ClickOnce's entry point (see below)
      LICENSE.txt, THIRD-PARTY-NOTICES*.txt the licence and the third-party notices (see below)
      WindowsClient.exe, *.dll, WinClient2.ico, ...
    WindowsClient_4_0_0_2\                  a later publish adds a folder; the old one is what a rollback uses
```

## Eight things worth knowing before changing it

**The manifests say `msil`, and must, even though the payload is `win-x64`.** ClickOnce starts a *managed* entry point named in the application manifest, and a .NET apphost is a native program with no managed metadata, so the entry point is mage's own `Launcher.exe` (`-AddLauncher` writes it into the payload with the program to start recorded in its `FILENAME` Win32 resource). That launcher is architecture-neutral, and `System.Deployment`'s validator requires the entry point's architecture to match the manifest's. Measured 2026-12-01 with `-Processor amd64`, which is what the payload really is: mage warns `MSB3187` and the install then fails outright with *Cannot continue. The application is improperly formatted*, whose detail log says `ManifestSemanticValidation` / *Specified `<entryPoint>` is not valid*. With `msil` both go away and the deployment installs. The cost: ClickOnce will not refuse the install on a machine the payload cannot run on, because `msil` means "any" - which today means a 32-bit Windows, of which there is no current edition.

**The launcher points at `WindowsClient.exe`, not `WindowsClient.dll`.** Given a `.dll` the launcher looks for a `dotnet` host on the machine; a self-contained payload carries its runtime in the apphost and must not depend on one being installed. (`Launcher.exe` is itself a .NET Framework 4.5 program. That costs nothing: ClickOnce *is* a .NET Framework feature, so a machine that can install a deployment at all has the runtime it needs.)

**Nothing in the payload is listed by hand.** `dotnet publish` produces the reference closure and mage generates the application manifest by reading the folder, so a project reference added to the client appears in the deployment with no edit here. `ui-windows-client-port` deleted the legacy project's fourteen-entry `PublishFile` list rather than carrying it over, and this is why there is nothing to carry.

**Trust is not configurable, and that is the end of the legacy settings.** `dotnet-mage` refuses `-TrustLevel` outright - *Setting trust level is not supported on .NET Core* - so the legacy project's `TargetZone`, `UseApplicationTrust` and partial-trust machinery have no counterpart and no replacement. A ClickOnce .NET application runs in full trust.

**NOTE: `dotnet-mage -Verify` does not work in 10.0.0** — it answers *Internal error, please try again. Object reference not set to an instance of an object.* for a manifest it has just signed itself (measured 2026-12-01, on both manifests). Nothing here calls it, and the tool is not ours to fix; if a later version answers properly, this is the check to add. So a signature is checked by reading the manifest instead: a signed one carries a `<Signature>` element and a `<publisherIdentity>` naming the certificate's subject, and its `assemblyIdentity` carries a real `publicKeyToken` where an unsigned one carries sixteen zeros. That token is the concrete form of "changing the certificate orphans existing installations".

**The whole deployment is built in a staging folder and moved into place last.** A failure anywhere - a build error, an unreadable certificate, a signing step that fails - leaves what is already published exactly as it was, rather than a half-written manifest set beside a payload that no longer matches it. The version guard is in the same step: re-running for a version already published is fine when the payload has not changed, and an error naming the differing files when it has, because an installed client compares versions and nothing else and would never see the change. `-Force` is the deliberate override.

**The payload carries the licence and the third-party notices**, copied in by `Copy-LicenceFilesToPayload` beside the application icon: `LICENSE` from the repository root, published as `LICENSE.txt` - the repository's file has no extension, and an extensionless payload file is the one kind a web server cannot be given a MIME type for - and `THIRD-PARTY-NOTICES.txt`, and the .NET runtime's own two notice files out of the runtime packs this publish used, read from the payload's own `.deps.json` and the NuGet packages folder. A ClickOnce deployment installs other people's code as much as the MSI does, and most of those licences require their notice to accompany the binaries. Three consequences. The notice is the whole **product's**, so it names components this payload does not carry - a catalog store, the server-side libraries - which is deliberate: naming one component too many is better than leaving out one that is there. A **framework-dependent** payload carries no .NET runtime, so the two runtime notices are not copied into it, and the script says so as it runs. And this **changed the payload**, so the first publish after it needs a version number that has not been published before, or `-Force`: the guard above sees the new files and refuses, correctly.

**NOTE:** the install image derives those two runtime-pack notices the same way, in MSBuild, in `installer/image/InstallImage.csproj` - the same rule written twice, in two languages, because the MSI and the ClickOnce deployment are built by different machinery and neither can call the other. Both sites carry this note. If a third consumer ever needs the rule, move it somewhere all of them can read rather than writing it a third time.

## What was verified by hand, and what was not

There is **no automated test**, and under this project's testing rule there is nothing here to pin: the deployment is produced by two documented tools, and the behaviour that matters - a published deployment installing and running on a user's machine - is not reachable from a test process. This is the checklist a person walks instead, and all of it was walked on 2026-12-01, unelevated, with the deployment installed from a local folder (a `file://`-resolved address is a valid ClickOnce deployment and needs no web server):

1. **A self-contained deployment installs and the client works.** Installed from the link, no elevation at any point, a Start-menu entry and an Add/Remove Programs entry; started from the Start-menu entry, connected to a server over the network and opened a derived browse form and its edit form on real data. That last step is the only thing that proves the payload is complete.
2. **An update reaches an installed client.** A second version with one changed file, published to the same address: restarting the installed client offered it *before starting*, with OK and Skip, and the new version ran from a new store folder.
3. **The version guard.** Refuses a changed payload under a published version and names the differing files; re-publishing an unchanged payload replaces the manifests only; `-Force` warns and replaces.
4. **`-FrameworkDependent -MapFileExtensions`.** Every payload file named `<name>.deploy` except the application manifest; installed as an update, ClickOnce stripped the extensions in the store and the client ran. Not yet exercised as a *first* install.
5. **Rollback and uninstall**, both from Add/Remove Programs' maintenance dialog.
6. **Signing**, with a throwaway self-signed certificate: both manifests signed, the deployment manifest carrying a `<Signature>` and a real `publicKeyToken`, and the signed deployment installing. `-CertificateFile` with `-CertificatePassword` and `-CertificateThumbprint` were both exercised; `-TimestampUrl` has not been.
7. **A non-embedded in-process alias from a ClickOnce installation.** It works and binds its port in the client's own process, and Windows prompts for the firewall naming the client's path *inside the store*, so the prompt returns after every update. It needs an instance whose library directory points at a copy of the libraries, because a ClickOnce payload carries none.
8. **A 3.x client's settings are not inherited.** The 4.0 client starts with an empty alias list on a machine that has a 3.x one, which is the versioned-settings move the migration notes record.

**The licence files were added to the payload afterwards, by `debt-ship-third-party-licence-notices`, and no publish has been run since.** The change is four `Copy-Item` calls and the derivation of two paths; it was read against the script and checked against a real self-contained payload's `.deps.json` and the packs in the NuGet folder, and the file counts above are counted rather than re-published. What a run would still prove: that the four files reach the application manifest (they are in the folder mage reads, as the icon is), and that the version guard reports them, which is the documented consequence rather than a defect. Walk steps 1 and 3 again at the next publish and say so here. The review of that ticket renamed the licence file in the payload to `LICENSE.txt` and ran the same harness again (four files self-contained, two framework-dependent, with the names and byte sizes above); why it carries an extension is reasoned from this project's own MIME-type guidance on the operator's page and from ClickOnce's `.deploy` mechanism, not from a web server, because no web server was available to try it on.

Two things that run could **not** cover, and both leave a claim on the operator's page resting on Microsoft's documentation rather than on a measurement. **A certificate a machine actually trusts:** a self-signed one produces a working signature and the same *Unknown Publisher* install prompt as no certificate at all, so what a user sees with a real code-signing certificate has not been seen here. **A web server:** every install and update came from a local folder, so the MIME-type section of the operator's page is the part most likely to be wrong in a way a site hits first. A UNC address was checked only as far as the address written into the deployment manifest.
