# Deploying the Windows Client

The Windows client can be installed on a user's machine in two ways. The **installer** (`Dataphor.msi`) puts the whole product — server, development environment, client and documentation — under `%ProgramFiles%`, needs administrative rights, and is described in [Installing Dataphor](installing-dataphor.md). **ClickOnce** is the other way, and this page is about it: you publish the client to a web server or a file share once, send your users a link, and each user installs it for themselves with no administrative rights and no help from you. When you publish a new release to the same place, every installed client offers it to its user the next time they start it.

ClickOnce deploys the **client only**. It does not install a server, and it carries no Dataphor libraries, so the users of a ClickOnce-deployed client connect to a Dataphor server somewhere on the network.

## What a user ends up with

- A Start-menu entry under the publisher name you set — **Alphora** by default — called **Dataphor Windows Client**, or whatever name you publish it under.
- An entry in Add/Remove Programs with the published version, from which the user can remove the client or roll it back to the previous version.
- The client's files in the per-user ClickOnce store under `%LocalAppData%\Apps\2.0\`. Nothing is written to `%ProgramFiles%`, and nothing in the installation needs administrative rights — not the install, not the first run, not an update.
- The client's own settings — the connection aliases it remembers — in `%AppData%\Alphora\Dataphor\4\Aliases.config`, outside the store, so they survive updates and a rollback. The client also writes the machine-wide half of that list, `%ProgramData%\Alphora\Dataphor\4\Aliases.config`, which it has always done and which needs no administrative rights; on a machine with no Dataphor installed it will usually be an empty list.
- The product's licence, as `LICENSE.txt`, and the third-party licence notices — `THIRD-PARTY-NOTICES.txt`, and the .NET runtime's own two where the payload carries a runtime — among the client's files in the store. The client installs code written by other authors, and most of those licences ask for their notice to accompany the binaries, so the notice goes where the binaries go. One thing to know if a user asks: `THIRD-PARTY-NOTICES.txt` is the whole product's, so it names components this deployment does not carry — a catalog store, the server-side libraries. That is deliberate, and the safer way round: naming a component too many misleads nobody, where leaving out one that is really installed would.

## Publishing a release

The publish script is `installer\clickonce\Publish-WindowsClient.ps1` in the Dataphor source tree. It needs the .NET SDK and one tool, installed once per machine that publishes:

```powershell
dotnet tool install --global Microsoft.DotNet.Mage --version 10.0.0
```

Then, from a checkout:

```powershell
.\installer\clickonce\Publish-WindowsClient.ps1 `
    -DeploymentUrl https://apps.example.com/dataphor-client `
    -Version 4.0.0.1 `
    -CertificateThumbprint <your code-signing certificate's thumbprint>
```

Three arguments carry all the decisions:

**`-DeploymentUrl`** is the address you are going to copy the deployment to — an `https://` URL, a UNC path such as `\\fileserver\apps\dataphor-client`, or a local folder for a trial. There is no default, deliberately. **An installed client remembers this address and no other**: if you later move the deployment, every installation made from the old address stops finding updates and has to be removed and installed again. Decide the address before the first release and keep it.

**`-Version`** is the four-part version of this release, and it is the *only* thing ClickOnce compares when deciding whether an update exists. It has no default, because the client's assembly version is `4.0.0.0` in every build and publishing every release under that would produce a deployment that never updates. Give each release a higher version than the last; the script refuses to replace a version already published with a different payload rather than let you make a deployment that cannot update.

That guard has one consequence worth knowing about if you are already publishing. The payload gained four files when the licence and the third-party notices were added to it — two with `-FrameworkDependent`, which carries no .NET runtime and so needs none of its notices — so re-running the script for a version you published before that **is** a changed payload and it will be refused, naming the new files. Publish the next version instead, which is what an installed client is looking for anyway; `-Force` is there for a version you have not handed out.

**The certificate** is yours. Dataphor ships none. Pass either `-CertificateThumbprint` for a certificate in the machine's or your own certificate store, or `-CertificateFile` (with `-CertificatePassword` if it needs one) for a `.pfx`. `-TimestampUrl` is worth adding so that the signature stays verifiable after the certificate expires. See [Signing](#signing) below, which is the part of this page most worth reading twice.

The script prints what it produced and where. Other arguments worth knowing:

| Argument | What it does |
|---|---|
| `-ProductName` | The name the user sees, on the Start-menu entry and in Add/Remove Programs. The default is `Dataphor Windows Client`. **Part of the deployment's identity** — see [Signing](#signing). |
| `-Publisher` | The publisher name the user sees, and the Start-menu folder the entry goes in. The default is `Alphora`. |
| `-SupportUrl` | A page for the user to go to for help, shown in Add/Remove Programs. |
| `-OutputPath` | Where to build the deployment. The default is `artifacts\clickonce\release` in the source tree. |
| `-MapFileExtensions` | Publish every payload file with `.deploy` added to its name — see [Putting it on a web server or a file share](#putting-it-on-a-web-server-or-a-file-share). |
| `-FrameworkDependent` | Publish a smaller payload that needs .NET installed on the user's machine — see [What the user's machine needs](#what-the-users-machine-needs). |
| `-Force` | Replace an already-published version whose payload has changed. Only for a version that has not been handed out. |

## Putting it on a web server or a file share

Copy **everything** in the output folder — `WindowsClient.application` and the whole `Application Files` folder — to the address you gave as `-DeploymentUrl`, keeping the folder structure. Those two are the whole deployment: a run that failed part-way leaves a `.staging` folder behind as well, which is not part of it and can be deleted. Users then install from

```
https://apps.example.com/dataphor-client/WindowsClient.application
```

which is the link to put in an email, on an intranet page or in a shortcut. A UNC path works the same way: `\\fileserver\apps\dataphor-client\WindowsClient.application`.

**A file share needs nothing else.** Give the users read access to the folder and you are done.

**A web server needs its MIME types set**, and this is the one thing that bites. A server that will not serve a file type simply refuses it, and the install fails with a message that does not say which file was refused. Two cases:

- `.application` must be served, as `application/x-ms-application`. Internet Information Services has this mapping out of the box; other web servers usually do not.
- The payload is ordinary files — `.dll`, `.exe`, `.json`, `.ico`, `.txt` — and a locked-down server may refuse some of them. Rather than unblocking each extension, publish with **`-MapFileExtensions`**: every payload file is then named `<name>.deploy` and one MIME type (`application/octet-stream`) covers the whole payload. ClickOnce strips the extension again on the user's machine. `.manifest` files are never renamed, so add `application/x-ms-manifest` for those.

## What the user's machine needs

**Nothing, by default.** The payload is published self-contained: it carries its own copy of .NET, so a machine with no .NET installed at all can run the client. This is deliberate, and it is worth knowing why. The client needs **three** shared .NET frameworks, not one — the base runtime, the Windows Desktop runtime and the **ASP.NET Core** runtime, the last because the client can host a Dataphor server inside its own process (see [Hosting a server inside the client](#hosting-a-server-inside-the-client)). A machine with only the .NET Desktop Runtime installed cannot start it. Rather than ask you to install the ASP.NET Core runtime on every end-user desktop, the deployment carries what it needs.

The cost is size. Measured in Release on 2026-12-01, plus the licence files the script has copied into the payload since (four of them self-contained, two framework-dependent, 186 KB and 54 KB — counted, not re-published):

| Payload | Files | Size |
|---|---|---|
| Self-contained (the default) | 451 | 214.6 MiB |
| Framework-dependent (`-FrameworkDependent`) | 63 | 34.5 MiB |

Two things take the sting out of the larger figure. **Only the first install downloads all of it**: ClickOnce updates are differential, so a later release costs a user only the files that changed. And the size is on the wire and on disk, not in memory or in start-up time.

Publish with `-FrameworkDependent` if you would rather manage the runtimes yourself. Each user's machine then needs **both** the .NET Desktop Runtime 10 and the ASP.NET Core Runtime 10 — installing only the first is the mistake to expect — or the .NET 10 SDK, which includes both.

ClickOnce itself is a Windows feature built on the .NET Framework that ships as part of Windows — not on the .NET 10 runtime the client itself uses — so there is no prerequisite to install for the deployment mechanism.

## Signing

**Sign with your own code-signing certificate.** The certificate's identity is what the user is shown when they install, and what Windows checks on every update.

Without a certificate the deployment still installs, and this is useful for a trial, but the user is asked to confirm an installation from an unverified publisher: *Publisher cannot be verified. Are you sure you want to install this application?*, with the publisher shown as **Unknown Publisher**. The certificate is what replaces that with the publisher's own name — and only a certificate that chains to a root the user's machine trusts does: a self-signed one produces exactly the same warning as no certificate at all, so it buys nothing beyond a working signature. Use a code-signing certificate from a certificate authority, or one issued by your own organisation's authority if its root is deployed to your users' machines.

**Then keep using the same certificate.** A ClickOnce deployment's *identity* is made of its name, its architecture and **the public key of the certificate it was signed with**. Change any of the three and the deployment you publish is a different application as far as Windows is concerned: existing installations will not update to it, nothing tells the user why, and each of them has to be removed and installed again from the link. In practice that means:

- Renew the certificate rather than replacing it with one from a different key, and keep a plan for the day the key really does have to change.
- Do not change `-ProductName` between releases. Pick the name users should see before the first release.
- Do not change `-DeploymentUrl`, which is not part of the identity but has the same effect for a different reason: an installed client looks for updates at the address it was installed from.

## How an update reaches a user

Publish the new version with a higher `-Version` and copy it to the same address. Copy the whole output folder again: the new version is a new folder under `Application Files`, beside the ones already there, and `WindowsClient.application` is rewritten to point at it. **Leave the older version folders in place** — they are what Add/Remove Programs' *Restore the application to its previous state* rolls back to.

Each installed client checks the address **before it starts**, so a user sees the new version the next time they run the client — not while they are using it, and not on a timer. They are asked once: *A new version of Dataphor Windows Client is available. Do you want to download it now?*, with **OK** and **Skip**. On OK the client downloads the changed files and starts the new version; on Skip it starts the old one and asks again next time.

There is no way to push an update to a user who never restarts the client, and no way to make one mandatory from this script. If you need a release to be mandatory, that is a `minimumRequiredVersion` in the deployment manifest, which the script does not set today.

## Upgrading a 3.x ClickOnce deployment

**Do not expect an installation made by a 3.x ClickOnce deployment to update itself to 4.0.** Two reasons. A 3.x deployment's identity is the name and the signing certificate the site chose at the time, and nothing about a 4.0 publish is arranged to reproduce them — the name was taken from the project file's own `ProductName`, which was per-site. And even where the identity did match, nothing has tested a single ClickOnce update that replaces a .NET Framework payload with a self-contained .NET 10 one, so it is not a route to rely on for a release that matters.

What to do instead:

1. **Publish 4.0 to a new address** and leave the 3.x deployment exactly where it is. Both can be installed on one machine at the same time: they are separate applications with separate Start-menu entries, separate Add/Remove Programs entries and separate files.
2. **Send users the new link.** Each user installs 4.0 for themselves, as they did the first time.
3. **Retire the 3.x deployment** when everyone has moved, by removing its folder. An installation whose address has gone keeps working; it simply stops finding updates.

**A user's connection aliases do not come across.** The 4.0 client keeps them in `%AppData%\Alphora\Dataphor\4\Aliases.config` and the 3.x client in `…\Dataphor\3\Aliases.config`; the 4.0 client does not read the 3.x file. To keep a user's saved aliases, copy that one file from the `3` folder to the `4` folder before they first start the 4.0 client — and bear in mind that a 4.0 client is not expected to connect to a 3.1 server, so the aliases worth copying are the ones that will point at upgraded servers. The development environment's and the configuration utility's own settings move the same way, from `%AppData%\Alphora\Dataphor\3.1\` to `%AppData%\Alphora\Dataphor\4.0\`, but those belong to the full product rather than to a ClickOnce-deployed client.

## Hosting a server inside the client

A connection alias can start a Dataphor server inside the client's own process instead of connecting to one over the network. Two kinds exist, and a ClickOnce installation treats them differently from an installed product:

- An **embedded** in-process alias (the *Embedded Server?* box set in the alias editor) starts a server with no network endpoints.
- A **non-embedded** in-process alias starts a full server, with the same network endpoints a service would serve. It therefore **binds ports inside the client's process**, and the first time it does, Windows shows its own firewall prompt — *Windows Defender Firewall has blocked some features of Alphora Dataphor - Frontend Windows Client Executable* — naming the client's path inside the ClickOnce store. That path changes with every update, so the prompt comes back after each new version until the user allows it again. Answering it needs administrative rights; declining it does not stop a client that connects to `localhost`.

Either kind needs a server instance configured on the machine, with a library directory holding the Dataphor libraries — and a ClickOnce deployment carries no libraries. So an in-process alias from a ClickOnce installation is for a machine that also has the full product installed, not for an ordinary user's desktop. **A ClickOnce-deployed client is a client**: point it at a server on the network.

## Troubleshooting

**The install fails with *Cannot continue. The application is improperly formatted*, or with a message naming a file it could not read.** Click **Details** in the dialog: ClickOnce writes a log and opens it, and the log names the file and the reason. The usual causes are a web server that will not serve one of the file types (see the MIME types above) and an incomplete copy of the `Application Files` folder.

**The user is asked to install again rather than offered an update.** The deployment's identity has changed: a different certificate, a different `-ProductName`, or a link to a different address. See [Signing](#signing).

**Nothing happens when a user opens the link.** The browser may be downloading `WindowsClient.application` as a file instead of handing it to ClickOnce. Opening the downloaded file works; the cause is at the browser or the web server's MIME type, not in the deployment.
