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
      WindowsClient.exe, *.dll, WinClient2.ico, ...
    WindowsClient_4_0_0_2\                  a later publish adds a folder; the old one is what a rollback uses
```

## Six things worth knowing before changing it

**The manifests say `msil`, and must, even though the payload is `win-x64`.** ClickOnce starts a *managed* entry point named in the application manifest, and a .NET apphost is a native program with no managed metadata, so the entry point is mage's own `Launcher.exe` (`-AddLauncher` writes it into the payload with the program to start recorded in its `FILENAME` Win32 resource). That launcher is architecture-neutral, and `System.Deployment`'s validator requires the entry point's architecture to match the manifest's. Measured 2026-12-01 with `-Processor amd64`, which is what the payload really is: mage warns `MSB3187` and the install then fails outright with *Cannot continue. The application is improperly formatted*, whose detail log says `ManifestSemanticValidation` / *Specified `<entryPoint>` is not valid*. With `msil` both go away and the deployment installs. The cost: ClickOnce will not refuse the install on a machine the payload cannot run on, because `msil` means "any" - which today means a 32-bit Windows, of which there is no current edition.

**The launcher points at `WindowsClient.exe`, not `WindowsClient.dll`.** Given a `.dll` the launcher looks for a `dotnet` host on the machine; a self-contained payload carries its runtime in the apphost and must not depend on one being installed. (`Launcher.exe` is itself a .NET Framework 4.5 program. That costs nothing: ClickOnce *is* a .NET Framework feature, so a machine that can install a deployment at all has the runtime it needs.)

**Nothing in the payload is listed by hand.** `dotnet publish` produces the reference closure and mage generates the application manifest by reading the folder, so a project reference added to the client appears in the deployment with no edit here. `ui-windows-client-port` deleted the legacy project's fourteen-entry `PublishFile` list rather than carrying it over, and this is why there is nothing to carry.

**Trust is not configurable, and that is the end of the legacy settings.** `dotnet-mage` refuses `-TrustLevel` outright - *Setting trust level is not supported on .NET Core* - so the legacy project's `TargetZone`, `UseApplicationTrust` and partial-trust machinery have no counterpart and no replacement. A ClickOnce .NET application runs in full trust.

**`dotnet-mage -Verify` does not work in 10.0.0** — it answers *Internal error, please try again. Object reference not set to an instance of an object.* for a manifest it has just signed itself (measured 2026-12-01, on both manifests). So a signature is checked by reading the manifest instead: a signed one carries a `<Signature>` element and a `<publisherIdentity>` naming the certificate's subject, and its `assemblyIdentity` carries a real `publicKeyToken` where an unsigned one carries sixteen zeros. That token is the concrete form of "changing the certificate orphans existing installations".

**The whole deployment is built in a staging folder and moved into place last.** A failure anywhere - a build error, an unreadable certificate, a signing step that fails - leaves what is already published exactly as it was, rather than a half-written manifest set beside a payload that no longer matches it. The version guard is in the same step: re-running for a version already published is fine when the payload has not changed, and an error naming the differing files when it has, because an installed client compares versions and nothing else and would never see the change. `-Force` is the deliberate override.

## What was verified by hand, and what was not

There is **no automated test**, and under this project's testing rule there is nothing here to pin: the deployment is produced by two documented tools, and the behaviour that matters - a published deployment installing and running on a user's machine - is not reachable from a test process. `installer-clickonce-client`'s review-stage ticket records the by-hand run in full: a self-contained deployment installed from a local folder with no elevation, started from its Start-menu entry, connected to a server over the network and opened derived browse and edit forms on real data; an update to a second version with one changed file taken from the same link; the version guard refusing a changed payload; a framework-dependent, `.deploy`-mapped third version installed as an update over the first two; a rollback and an uninstall; and a signed deployment installed from a throwaway self-signed certificate.

One thing that run could **not** cover: a deployment signed with a certificate a machine actually trusts. A self-signed certificate produces a working signature and the same *Unknown Publisher* install prompt as no certificate at all, so what a user sees with a real code-signing certificate is the one claim on the operator's page taken from Microsoft's documentation rather than measured here.
