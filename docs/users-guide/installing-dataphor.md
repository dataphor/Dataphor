# Installing Dataphor

## Summary

Dataphor is installed from one Windows Installer package: a per-machine, 64-bit MSI that puts the server, the development environment, the Windows client and this documentation on the machine, registers the default instance as a Windows service, and opens the firewall for it. This chapter says what it installs, what it registers, what it deliberately leaves alone, and the one case where an install finishes and no service appears.

[Administering Dataphor](administration.md) is the chapter to read next, or first: it is the path through everything an administrator does, of which installing is the first step.

## What the package is

One per-machine x64 MSI. Installing it needs administrative rights; nothing after it does — not the first server start, not the first run of the development environment or the client.

**The machine needs no .NET runtime installed first.** The product is published self-contained: the .NET runtime it needs ships inside the install folder, beside the binaries. That is why the package is large, and it is deliberate: the programs in it need three shared .NET frameworks between them rather than one (the base runtime, ASP.NET Core for a server's own endpoints, and the desktop framework for Dataphoria and the Windows client), and a locked-down machine should not have to acquire three runtimes before the product will start.

## What it installs

The install folder is

```
%ProgramFiles%\Alphora\Dataphor 4\
```

with three folders under it, and the licence and the third-party notices beside them:

| Path | What is in it |
|---|---|
| `bin\` | Every program, their assemblies and the .NET runtime itself |
| `Libraries\<Name>\` | The shipped D4 libraries, one folder each. A **sibling** of `bin\`, not a child — a server registering an instance the machine does not yet know gives it `<install>\Libraries` as its library directory, which only resolves if the binaries are one level down |
| `docs\` | This documentation, as Markdown, with `README.md` as its index |
| `LICENSE` | The product licence, the same text the installer's licence page shows |
| `THIRD-PARTY-NOTICES.txt` | The licences of every component Dataphor installs that Alphora did not write — see below. Two more files beside it, `THIRD-PARTY-NOTICES-dotnet-runtime.txt` and `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt`, are Microsoft's own notices for the .NET runtime the product installs |

**What the notices are for.** Dataphor installs code written by other people — a text editor control, database drivers, a docking window library, the .NET runtime itself — and each of those comes under its own licence. `THIRD-PARTY-NOTICES.txt` says which components those are, what version of each is installed, and what the terms are, with every licence's text in full. Using Dataphor asks nothing of you; the file is there to be read.

**If you redistribute Dataphor** — put it on a machine you do not own, build it into a product of your own, copy the install folder onto an image — then it matters: most of those licences require the notice to accompany the binaries, so the three files travel with whatever you hand on. Keeping them where the installer put them, at the root of the install folder, is enough. One of the components is under a copyleft licence (the text editor control, LGPL), which asks more of a redistributor than a notice; the file says which component and under which terms, and it is the place to start if you are deciding what you may do.

The development environment's about box, on its **Help** menu, names the file and opens it, so a user who needs it does not have to be told where it is.

The folder name carries the major version, which is what lets a 3.x installation stay exactly where it is. The install folder is choosable in the installer's own dialog, so **do not assume the path**: the installer records the folder it used in the registry, at

```
HKLM\Software\Alphora\Dataphor\4
```

value `InstallFolder`. That is what a deployment script, a shortcut or a scheduled task should read, appending `bin` for the programs. (Release 3.1 wrote no such value.)

The Start-menu folder is **Alphora Dataphor 4**, with a shortcut for each of the programs a person starts by hand — the Service Configuration Utility, Dataphoria, the Windows client — and one that opens the documentation folder.

## The features

Five features, in a tree the installer shows. **Server** is the root and cannot be deselected: everything else needs the assemblies and the runtime that live in `bin\`, so a selection without it would install a program that cannot start.

| Feature | What it adds |
|---|---|
| **Server** (required) | `bin\`, `Libraries\`, the licence, the three third-party notices, the registry value above, the Start-menu shortcut for the Service Configuration Utility, and the Windows event-log source |
| **Windows Service** | Registers the default instance as a Windows service, opens the firewall for it, and installs the service program `bin\DAEService.exe` |
| **Dataphoria** | A Start-menu shortcut for the development environment |
| **Windows Client** | A Start-menu shortcut for the Windows Frontend client, which renders an application's forms |
| **Documentation** | `docs\` and the Start-menu shortcut that opens it |

The programs themselves are not split per feature: `bin\` is installed whole, because the programs share one copy of the .NET runtime and nothing could keep a per-program split of it correct. So deselecting **Dataphoria** or **Windows Client** removes that program's Start-menu shortcut and leaves the program installed and startable from the install folder. **Documentation** and **Windows Service** are the two that really add or withhold files.

## What the Server and Windows Service features register

Besides copying files, an install with both features makes three changes to the machine. All three are declarative, so Windows Installer owns their rollback, and all three are removed on uninstall.

- **The Windows service for the default instance**, named and displayed as `Alphora Dataphor (Dataphor)`, one service per process, automatic start, running as **LocalSystem**, with the command line `"<install>\bin\DAEService.exe" -name "Dataphor"`. That is exactly the registration `dataphor server install`, `DAEService.exe -i` and the Service Configuration Utility write, so the four are interchangeable and replacing an installation's files in place needs no re-registration.
- **One inbound firewall exception**, named **Dataphor Server**, for `bin\DAEService.exe`. It is a program rule rather than a port rule, for the reason — and with the limits — set out under [Ports and firewall](administration.md#ports-and-firewall).
- **The Windows event-log source `Dataphor Server`**, in the event log named `Dataphor`. It comes with **Server** rather than with the service, because every way of hosting a server writes to it. A host deliberately skips its event-log output when the source does not exist, so creating it here is what makes a fresh installation's *first* server start appear in the event log along with every later one.

**The first start of that service is what creates the instance and its catalog**, which is also when its built-in `Admin` account is created - with no password, because that start runs under the service's own account and has nobody to ask. The instance says so in its own log at every start until there is one; `dataphor server set-admin-password --instance Dataphor`, run against the stopped instance from an elevated prompt, sets it. See [Security Posture](security-posture.md#the-built-in-admin-account-is-created-with-no-password).

**An upgrade re-registers the service from those defaults.** The previous product is removed before the new files land, so an operator's own changes to the registration — a start type set to Manual, a different log-on account — are reset and have to be reapplied. The instance, its catalog and its logs are untouched.

### The case where the install finishes and no service appears

**On a machine where a Windows service already holds the name `Alphora Dataphor (Dataphor)` and no 4.0 is installed, the Windows Service feature is not offered at all.** A release 3.x server registers that same name, so this is exactly what a machine with a 3.x deployment on it looks like.

That is deliberate, and the reason is worth knowing because the symptom is silent: the package must never take over a registration it did not make, and the same condition is what stops an upgrade or a repair of 4.0 from being turned into a silent *removal* of the service it is upgrading.

The visible effect is that the install finishes normally and no service appears. The remedy is to register it yourself, from an elevated prompt, once you have decided which instance it should serve and given that instance a free port:

```
dataphor server install --instance Reporting
dataphor server start --instance Reporting
```

Both commands, and what `install` registers, are in [Command-Line Tools](command-line-tools.md#dataphor-server-install-and-dataphor-server-uninstall); `DAEService.exe -i` and the Service Configuration Utility are the other two routes, in [Dataphor Service](dataphor-service.md#manual-installation).

One consequence of the feature carrying the service program: **with the feature off there is no `bin\DAEService.exe`** for `dataphor server install` to name. Windows Installer leaves no choice about that — a service registration's component must have the service executable as its key path. `DAEServer.exe` is the same program under its other name and hosts an instance from a console, so a machine without the service feature can still run a server; a machine that is to run one *as a service* wants the feature installed.

## Side by side with release 3.x

**A 3.x installation is left exactly where it is and keeps working.** A 4.0 install touches no 3.x file, removes no 3.x product and leaves its Add/Remove Programs entry alone. Three things keep the two apart: the install folder carries the major version (3.1 installed into 32-bit Program Files, at `%ProgramFiles(x86)%\Dataphor\`); the Start-menu folders differ (**Alphora Dataphor 4** against **Alphora Dataphor**); and each major version keeps its own machine instance list and its own instance folders, under `%ProgramData%\Alphora\Dataphor\4\` here where 3.1 used an unversioned folder.

Two things do collide, and they are an administrator's to settle:

- **The ports.** 3.x and 4.0 both default to 8061 for an instance and 8060 for the listener, so only one of the two can serve a default instance on a machine. Give the 4.0 instance a port of its own.
- **The service name.** Described above: where the 3.x service is registered, the 4.0 installer withholds its own service feature, and the 4.0 server is registered by hand under its own instance name.

**A 4.0 installation does not convert a 3.x catalog, and does not read one.** A new 4.0 instance starts with an empty catalog, which the application's own rebuild scripts populate — the same routine maintenance a deployment already does, described under [Rebuilding, exporting and checking a catalog](command-line-tools.md#rebuilding-exporting-and-checking-a-catalog). Nor does 4.0 read the instance settings 3.1 recorded: register the instance again and re-enter its port, library directories and device settings. The 3.1 settings file is untouched, so they are readable from it.

What an application, a deployment script or a custom C# extension will *notice* about 4.0 — settings that are gone, files that are no longer written, behaviour that changed — is the running record in `docs/migration-notes.md` and the pages beside it under `docs/migration-notes/`. Those are in the Dataphor source repository rather than in this installed documentation set; the index page of this set carries the repository's address.

## Upgrading and uninstalling

**An upgrade from an earlier 4.0 is a clean remove-then-install of the program files.** The previous product is removed first and the new files land after it, so the install folder ends up as this package defines it rather than as a merge of the two, and one Add/Remove Programs entry remains. If Dataphoria or the Windows client is running, the installer offers to close it rather than requiring a reboot. As above, the service registration is rewritten from the package's defaults.

**Instance data under `%ProgramData%\Alphora\Dataphor\4` is never removed** — not by an upgrade, and not by an uninstall. The package has no directory entry for it at all, which is how that promise is kept rather than merely intended. Read that in both directions, because both halves matter:

- **Nothing is lost.** An upgrade leaves every instance's catalog, logs, device data and library documents exactly as they were, and so does an uninstall followed by a reinstall.
- **Nothing is cleaned up either.** A machine that is finished with Dataphor has a folder left to delete by hand, and that folder holds the catalog, which holds recoverable passwords — so deleting it is a decision to make deliberately, and a copy to keep if the deployment might come back.

An uninstall removes the install folder, the registry value, the service registration, the firewall rule, the event-log source and the Start-menu folder. The event *log* named `Dataphor` is left behind, with its contents. On a machine that also runs a 3.x server, the event-log source is shared, as it always has been: installing 4.0 repoints it at the message table 4.0 ships, and uninstalling 4.0 removes it, after which a 3.x server recreates it at its next elevated start.

## The two ways to install that are not this package

**The Windows client alone, published for ClickOnce.** A user installs it from a link, with no administrative rights, and gets offered each new release the next time they start it. It deploys the client only — no server and no libraries — so it is for users who connect to a server on the network. [Deploying the Windows Client](deploying-the-windows-client.md) covers publishing, signing, updates and what a machine needs.

**A server registered by hand, from a copy of the binaries.** `DAEService.exe -i`, `dataphor server install` and the Service Configuration Utility each register a service without any installer being involved, which is what a second instance and a scripted deployment use. [Dataphor Service](dataphor-service.md#manual-installation) and [Command-Line Tools](command-line-tools.md#hosting-and-managing-instances) cover both.
