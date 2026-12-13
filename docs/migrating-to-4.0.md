# Migrating an application to Dataphor 4.0

This is the path for moving an existing Dataphor application from release 3.1 (.NET Framework) to release 4.0 (.NET 10): what to do, in the order to do it, and which record to read at each step. It is written to be followed with an application in front of you.

**It does not list the individual changes.** Those are the [migration notes](migration-notes.md) — an index with one page under [`migration-notes/`](migration-notes/) for each kind of thing an application contains. Every entry there carries a `Look for` cell naming the literal strings an application would hold if that change affects it, and the notes index says how to run a `grep` pass with them. This guide links **pages**, never individual entries, which has two consequences worth knowing: where this guide and an entry disagree, the entry is right and this guide should have linked it; and an entry added after this page was written needs no edit here, so a change that lands with its own note owes this document nothing — with one exception, which *What will have changed under you* states at the place it applies.

What the notes cannot express is **order** — that the catalog rebuild has to come after the libraries are in place, that the platform page has to be read before the engine pages, that the screens are what prove the migration. That ordering is why this page exists.

**Both documents are in the Dataphor source repository and are not installed with the product**, whose index page carries the repository's address. That is deliberate: this guide's substance is sending you into the notes pages, and a page in the installed set may not link outside it, so a shipped copy would have to either duplicate the entries or point at pages the reader does not have.

**One honest caveat.** The port has not yet been run end to end against a corpus of real applications. Everything below comes from what the port recorded as it changed each subsystem — a complete record of the changes, not a record of a completed migration. Expect to meet things no page here lists, and where a step says something is not yet known, that is literal.

## Before you start

**4.0 does not read a 3.x catalog and does not convert one.** A new 4.0 instance starts with an empty catalog, which the application's own scripts populate — the same routine maintenance a deployment already does. Nothing in this guide migrates a catalog file, because nothing can.

**What you need in hand:**

- the application's **D4 libraries** — a folder `<Name>\` per library, holding a descriptor `<Name>.d4l`, a `Documents\` folder, optionally an `Upgrades\` folder and optionally a compiled assembly;
- its **catalog rebuild scripts** — the D4 that creates its roles, rights, users, device users, tables, views and devices;
- its **form documents** (`.dfd`, `.dfdx`) and node type tables (`.dnt`), which are usually inside the libraries' `Documents\` folders;
- the **source** of any custom C# extension. Binaries built for 3.1 will not load on .NET 10, so source is not optional here.

**The 3.1 installation stays installed and keeps running throughout.** A 4.0 install touches no 3.1 file and removes no 3.1 product, and the two keep separate install folders, Start-menu folders, instance lists and instance folders. So this is not a cutover under time pressure: build the 4.0 side beside the running one and switch over when its screens work.

**Establish one thing first: does the application have custom C# at all?** *Recompile custom C# extensions* below is the long chapter and most applications skip it entirely. You have custom C# if any of these is true: a library folder holds an assembly the site built and the library's `.d4l` descriptor lists it; a program of the site's own hosts a Dataphor server; a program of the site's own connects through the data-access client or the ADO.NET provider; or the site wrote a control, a Frontend node or a development-environment extension. A form document's `scriptaction` is **not** custom C# in this sense — its code is compiled by the Frontend client when the form runs, not built into an assembly of yours, and it is covered under *Open the application* instead.

**One of those four answers reorders the chapters below.** Where the custom C# is an assembly inside a library — the first of them — *Recompile custom C# extensions* comes **before** *Rebuild the catalog*, not after it as the chapters are laid out. Registering a library loads each file its descriptor marks as an assembly, reads the registration attribute on it and asks that class for its D4 class names, all before it runs the library's `Register.d4`; so a library whose descriptor lists a 3.1 build has nothing a 4.0 server can register, and the rebuild stops there. `dataphor library validate` does not catch it: the check is that the file the descriptor names is present, not that it loads. The other three shapes are programs beside the server rather than inside it, and can be ported after the catalog stands up.

## Stand up a 4.0 instance

Mostly a pointer, because the administration chapters own this: [Installing Dataphor](users-guide/installing-dataphor.md) for what the package installs and registers, and [Administering Dataphor](users-guide/administration.md) for the instance, the ports, the firewall, the service, the `Admin` password and the logs, in the order an administrator meets them. [Side by side with release 3.x](users-guide/installing-dataphor.md#side-by-side-with-release-3x) is the half of that chapter this step depends on.

Four things belong here rather than there, because they are migration-specific:

- **Migrate onto a scratch instance until the rebuild is clean.** The rebuild step below is iterative and its `--fresh` option deletes a catalog outright. Point it at an instance you are willing to lose, and move to the instance that matters once the script set runs clean.
- **Point the library directories at a *copy* of the library folders.** A running server writes into its library directory: it creates a `General` folder there and may rewrite library descriptors. A rebuild starts a server, so a rebuild run against your only copy of the libraries modifies that copy.
- **Give the 4.0 instance a port of its own.** 3.x and 4.0 both default to 8061 for an instance and 8060 for the machine's listener, so only one of the two can serve a default instance on a machine.
- **Expect no 4.0 Windows service on a machine that runs a 3.x one.** The 3.x service already holds the name the 4.0 installer would register, and the installer declines to take over a registration it did not make; [the case where the install finishes and no service appears](users-guide/installing-dataphor.md#the-case-where-the-install-finishes-and-no-service-appears) says what to do instead.

Notes pages to run a `grep` pass against for this step: [deployment-and-hosting.md](migration-notes/deployment-and-hosting.md) and its sub-page [installing-and-the-service.md](migration-notes/deployment-and-hosting/installing-and-the-service.md) — the host executables and the service, instance folders and settings, ports; and [command-line-tools.md](migration-notes/command-line-tools.md) — the `dataphor` tool's commands and the five 3.1 executables they replace.

## Move the libraries and the form documents

The application *is* its libraries, so this step is what the rebuild step registers and what the client step opens. Do it before either.

**A library's name is its folder's name.** A server looks in each library directory for a folder `<Name>` holding `<Name>.d4l`, and the name the descriptor declares inside itself is ignored — so a folder renamed on the way across is a different library that no requisite finds. This is the single most common way a deployment ends up with an application that is not installed.

**Check the copy on disk before a server sees it.** `dataphor library validate --library-directory <your copy>` reads the folders with the same deserializer the server uses and reports every problem it finds: a descriptor that is missing or does not parse, a file the descriptor lists that is not there, a requisite library missing or at a version the requisite does not accept, a document whose file name is not a name a server will list it under, and a document that does not parse. It reaches no server and starts no engine, so it can run on a build machine. [Libraries](users-guide/command-line-tools.md#libraries) has it in full, including that **parsing is not compiling**: a library that validates can still fail to register, because what a registration script *does* needs a catalog to do it against.

**The file formats are unchanged.** `.d4l`, `.dfd`, `.dfdx` and `.dnt` keep their formats, so the files move as they are; there is no conversion step for a form document.

**Register from scripts; do not try to upgrade a library in place.** `UpgradeLibrary` records the descriptor's version whether or not an upgrade script ran, and several shipped libraries' `Upgrades\` folders stop well below the version their descriptors claim, so an in-place upgrade does not acquire the objects a later registration script added. Registration from the current scripts is the supported route, and it is what the next step does.

Notes pages for this step: [catalog-and-libraries.md](migration-notes/catalog-and-libraries.md) — the catalog store, `.d4l` descriptors, registration, attach and upgrade, the `System` library's version, and how a library assembly finds its private dependencies; and [forms-and-the-windows-client.md](migration-notes/forms-and-the-windows-client.md) — form documents and node behaviour.

## Rebuild the catalog

The command, with every option that decides what it does, is [Rebuilding, exporting and checking a catalog](users-guide/command-line-tools.md#rebuilding-exporting-and-checking-a-catalog). What is migration-specific is this:

**If a library's descriptor lists an assembly, rebuild that assembly before running this step**, for the reason under *Before you start*: registration loads it.

**The accounts live only in the catalog store, so they exist only in whatever script creates them.** Users, roles, rights and device users are in no library and in no form document: they are rows in the store that `--fresh` deletes and that nothing else recreates. A 3.1 deployment whose catalog was built by hand — through the development environment's Manage Users form, say — has no such script and **needs one written before the first rebuild**, or the rebuilt instance has an empty security model and the application's own rights grants fail. Producing it from the 3.1 side is the obvious move and is one of the things nobody has tried: 4.0 writes the equivalent script itself (`dataphor catalog export --server-state`), carrying each password in the form the store keeps, but whether a script of *3.1's* stored passwords is accepted by a 4.0 server is not known. Budget for writing this script by hand.

**Whatever that script set ends up containing, treat it as a secret.** It carries every account's password and every device user's, in whatever form the release stores. [Security Posture](users-guide/security-posture.md) states what this release does and does not protect, and is the page to read on that subject rather than this one — some of it is still being settled and will change there.

**`--fresh` is how you iterate.** The rebuild is meant to be run again and again until it is clean, and `--fresh` is what makes each run start from the same place. Four things about it are worth knowing before the first run: it **destroys** the instance's catalog and everything in it, with no undo; it needs `--in-process` and so a stopped deployment, because it deletes a file on this machine; it only works where the catalog is a file, which is the default SQLite store; and in a script — anywhere standard input is redirected — it is refused unless `--yes` is given. [`dataphor catalog rebuild`](users-guide/command-line-tools.md#dataphor-catalog-rebuild) has the rest, including that **every `--script` file is read before anything happens**, so a mistyped file name stops the run rather than leaving the instance half rebuilt, and that the current library is put back after the registrations so that where a script's objects land does not depend on what was registered before it.

**Finish each pass with `dataphor catalog verify`**, which asks the server for every object it holds, so an object that no longer loads is found now rather than when a user opens a form. And **restart every client** afterwards: a rebuilt catalog numbers its objects from the beginning, so a client connected across the rebuild holds a cached catalog whose identifiers now mean something else.

Notes pages for what the scripts themselves may now compile or behave differently: [d4-language.md](migration-notes/d4-language.md) — statements, expressions, operator signatures, the D4 class names the shipped libraries register, error codes — with its sub-pages [printed-and-scripted-d4.md](migration-notes/d4-language/printed-and-scripted-d4.md), for a script set that is compared against stored or generated D4 as text, [defaults-checks-and-handlers.md](migration-notes/d4-language/defaults-checks-and-handlers.md), and [server-links.md](migration-notes/d4-language/server-links.md) for a script set that creates a server link; [d4-transactions.md](migration-notes/d4-transactions.md) — transactions, application transactions, isolation levels, rights and ownership; and [devices-and-connections.md](migration-notes/devices-and-connections.md), because registering a library reconciles its devices against the databases behind them, so a device in the script set reaches a back end at this step.

## Recompile custom C# extensions

Skip this chapter if the application has no custom C#; it is the longest one and most applications do not need it. Where the custom C# is an assembly a library's descriptor lists, this chapter comes before *Rebuild the catalog* rather than after it, for the reason under *Before you start*.

### What a 4.0 extension project looks like

- An **SDK-style project** targeting **`net10.0`**, or **`net10.0-windows`** for anything that touches the user interface. A `net10.0-windows` project can reference a `net10.0` library, so a shared layer need not be a Windows target.
- **Reference the Dataphor assemblies at version `4.0.0.0`**, public key token `5202040c6ce50aea`. Assembly names, namespaces and the signing key are unchanged from 3.1, so no `using` line changes; remove binding redirects and exact-version references to 3.1 assemblies. Rebuild from source: a binary built for 3.1 will not load, whatever its references say. [Assemblies and projects](architecture/assemblies.md) says which assembly holds what.
- **Every third-party component needs a version that supports .NET 10.** Inventory them early: user-interface and reporting suites built for .NET Framework are the usual blockers, and they are the ones that can stop a port rather than slow it. Dataphor's own moved too, which matters where an extension references the same thing: Newtonsoft.Json 13 in place of 9; `Microsoft.Data.SqlClient` in place of `System.Data.SqlClient`; the code editor as the `ICSharpCode.TextEditorEx` package, the same control under a changed **assembly** name with an unchanged namespace; and DockPanel Suite 3.1.1 in place of the WeifenLuo 2.2 binary.

[Contributing](contributing/README.md#what-you-need) says what has to be installed to build against the tree at all.

### The pages, in the order to read them

Each is one kind of extension code, so skip the ones you have none of.

1. **[extensions-platform.md](migration-notes/extensions-platform.md)** — assembly names, versions and strong names, the .NET APIs that are gone or throw at run time, and package versions. **Start here**, for two reasons: these are what fail the build rather than the behaviour, and the removed-API list (.NET Remoting, `AppDomain` creation, `Delegate.BeginInvoke`, `Thread.Abort`, `BinaryFormatter`, CodeDom compilation, code access security attributes, `System.Web` except `HttpUtility`, WCF service hosting) decides whether a component can be ported at all before you spend time on the rest. Some of those compile on .NET 10 and throw when first used, so a clean build is not evidence.
2. **[extensions-engine.md](migration-notes/extensions-engine.md)** — the public engine, compiler and runtime types an extension builds against; with its sub-page **[value-ownership.md](migration-notes/extensions-engine/value-ownership.md)**, which is who owns a value a plan node is handed or hands back. Read value-ownership if you wrote a plan node, a device operator or a C# operator implementation: its rules changed rather than its names, so again a build that succeeds says nothing.
3. **[extensions-catalog.md](migration-notes/extensions-catalog.md)** — the catalog device session, the store abstraction and schema object identity. For a catalog store of your own, or code that reaches the catalog device directly.
4. **[extensions-client-and-protocol.md](migration-notes/extensions-client-and-protocol.md)** — what a program that *hosts* a server contains: the WCF contracts and service classes, the hosts, and the server-side connection and session surface. Its sub-page **[client-and-provider.md](migration-notes/extensions-client-and-protocol/client-and-provider.md)** is the other direction: what a program that *connects* to a server contains, the client classes and their channels, the keep-alive, the alias list and the ADO.NET provider.
5. **[extensions-user-interface.md](migration-notes/extensions-user-interface.md)** — the controls, the Frontend client and the development environment's public surface; with three sub-pages. **[resolution-and-dots.md](migration-notes/extensions-user-interface/resolution-and-dots.md)** is what the development environment, the design-time dialogs and the control library's settable sizes now draw at the display's own resolution rather than at 96 dots per inch. **[menus-and-toolbars.md](migration-notes/extensions-user-interface/menus-and-toolbars.md)** is the theme that catches most code: the old Windows Forms menu and bar classes (`ContextMenu`, `MenuItem`, `MainMenu`, `ToolBar`, `StatusBar`) compile on .NET 10 and throw when constructed, and Dataphor's own controls and nodes moved to the `…Strip` types, so a subclass or a caller of them moves with them. **[design-time-dialogs.md](migration-notes/extensions-user-interface/design-time-dialogs.md)** is the dialogs the property grid opens over a derived form's adorn expressions, constraints, orders, keys and metadata tags: read it if an extension of yours derives from one of those forms or opens one.
6. **[building-from-source.md](migration-notes/building-from-source.md)** — for anyone who builds against the tree rather than against shipped assemblies: the folder reorganization (`src/`, `libraries/`, `samples/`, `tests/`, `external/`), the renamed engine project, the one solution `Dataphor.slnx` that the build uses, and the per-project `artifacts/bin/` output folders a project reference by path has to follow.

## Open the application

This is the step that proves the migration, so it is worth being explicit about what *done* means: **every screen the application has opens, and behaves** — the browse forms, the detail forms, the order choosers, the lookups, the actions. A rebuild that reports no errors and a build that produces assemblies are both necessary, and neither is the test.

Open them with the **Windows client** (`WindowsClient.exe`); use the **development environment** (`Dataphoria.exe`) for the same forms when you want the designer and the script editor beside them. Where the application is deployed to users over ClickOnce, [Deploying the Windows Client](users-guide/deploying-the-windows-client.md) covers publishing, signing and updates, and its [Upgrading a 3.x ClickOnce deployment](users-guide/deploying-the-windows-client.md#upgrading-a-3x-clickonce-deployment) section is the one to read first: a 3.x deployment does **not** update itself to 4.0, the route is to publish 4.0 to a new address and send users the new link, and a user's saved connection aliases do not come across unless one file is copied.

**Expect the screens to look different.** Both programs now draw at the display's real resolution, where 3.1 was drawn at 96 dots per inch and stretched by Windows. A size written as a fixed number of dots in a form document is read as a dot on a 96-dot display and scaled, so a form is laid out as it was — but drawn sharp, and a layout that depended on the stretching is where to look if something is crowded.

Notes pages for this step: [forms-and-the-windows-client.md](migration-notes/forms-and-the-windows-client.md) — form documents, node behaviour, script actions and the client's own behaviour, with its sub-pages [element-sizes.md](migration-notes/forms-and-the-windows-client/element-sizes.md) for how big an element on a form is and [saving-in-the-designer.md](migration-notes/forms-and-the-windows-client/saving-in-the-designer.md) for what a designer save writes — and [extensions-user-interface.md](migration-notes/extensions-user-interface.md), with its sub-pages [resolution-and-dots.md](migration-notes/extensions-user-interface/resolution-and-dots.md), [menus-and-toolbars.md](migration-notes/extensions-user-interface/menus-and-toolbars.md) and [design-time-dialogs.md](migration-notes/extensions-user-interface/design-time-dialogs.md), for the development environment. [Node type checklist](contributing/node-type-checklist.md) records which user-interface elements have been seen working on .NET 10 and which have not, which is the honest answer to "has anyone opened a form like mine".

## What will have changed under you

The `grep` pass over the `Look for` terms is a good first filter and a bad last one. Two classes of recorded change it does not catch, and between them they are where a migration that looked finished stops being finished.

**Changes with no literal string at all.** Where a change leaves nothing in an application to search for, its entry's `Look for` cell says `nothing literal` and names how to tell instead — usually a question about the deployment rather than about the files. Run the command rather than trusting a count: it returned twenty-six hits on fifteen pages when this was measured, on 2026-12-12, and this lists whatever they are now:

```
grep -rn "nothing literal" docs/migration-notes/
```

The pages are [deployment-and-hosting.md](migration-notes/deployment-and-hosting.md) (the most of any page — what is true of a deployment rather than of its files: how a console host is stopped, the `Admin` account with no password, which runtime a client machine needs), [extensions-platform.md](migration-notes/extensions-platform.md) (what is true of every extension, which is why nothing in one names it), [catalog-and-libraries.md](migration-notes/catalog-and-libraries.md), [command-line-tools.md](migration-notes/command-line-tools.md), [extensions-engine.md](migration-notes/extensions-engine.md), [value-ownership.md](migration-notes/extensions-engine/value-ownership.md), [resolution-and-dots.md](migration-notes/extensions-user-interface/resolution-and-dots.md), [forms-and-the-windows-client.md](migration-notes/forms-and-the-windows-client.md), [saving-in-the-designer.md](migration-notes/forms-and-the-windows-client/saving-in-the-designer.md), [adopting-an-existing-schema.md](migration-notes/devices-and-connections/adopting-an-existing-schema.md), [client-and-provider.md](migration-notes/extensions-client-and-protocol/client-and-provider.md), [d4-language.md](migration-notes/d4-language.md), [column-types-a-device-adopts.md](migration-notes/devices-and-connections/column-types-a-device-adopts.md), [operators-pushed-into-a-device.md](migration-notes/devices-and-connections/operators-pushed-into-a-device.md) and [devices-and-connections.md](migration-notes/devices-and-connections.md).

Of those twenty-six hits, twenty-two are cells whose whole `Look for` is the form, which is the count `check_notes.py` prints — so that line of its output, not a `grep -c`, is the figure to quote. The other four are not entries of this kind and are why the two numbers differ: three cells name some search terms and say `nothing literal` for what is left over (on [d4-language.md](migration-notes/d4-language.md), [adopting-an-existing-schema.md](migration-notes/devices-and-connections/adopting-an-existing-schema.md) and [column-types-a-device-adopts.md](migration-notes/devices-and-connections/column-types-a-device-adopts.md)), and one is the phrase used inside an entry's own prose on [devices-and-connections.md](migration-notes/devices-and-connections.md), whose `Look for` cell names error codes. A hybrid cell still has to be read the way this section says, which is why its page is listed.

That list of pages is the one thing on this page a later entry can leave short — a `nothing literal` entry added on a page not named above would not show up here — which is why *How to maintain it* in the notes index names it.

**Changes whose terms are real but tell you nothing.** This is the larger class and the one worth slowing down for. Three pages record behaviour that changed under code that does not name it:

- **[d4-values.md](migration-notes/d4-values.md)** — value lifetime, and the subject of this class. Its terms are `Binary`, `Graphic`, `var`, `foreach`, `.Value`: words an application either contains everywhere or does not contain at all while being squarely affected, because a form that edits a picture column and an operator that passes a document value through a user-defined scalar type contain none of them. Several of its entries change what an existing script observes rather than whether it runs.
- **[d4-transactions.md](migration-notes/d4-transactions.md)** — transactions, isolation levels and rights. `BeginTransaction`, `commit` and `revoke` are in every script of any size, so a hit on them means *read the page*, not *you are affected*. Several entries are a rollback, a commit failure or a rights change behaving differently with no statement changing.
- **[defaults-checks-and-handlers.md](migration-notes/d4-language/defaults-checks-and-handlers.md)** — what a client outside the server, which in practice means a form, is told about a column's or a table's default, check and handler *while it is running*. Nothing in a form document says this; what tells you is that the application has forms that edit data, which is all of them.

So: the `grep` pass finds what to change. **Running the application is what finds what changed.** Open the screens, run the script set, and exercise the paths that write pictures and documents, the ones that hold a transaction across more than one statement, and the ones whose forms depend on a default or a check. If your application has automated tests of its own, this is the step they pay for themselves at.

## Checklist

- [ ] Confirmed the application has no 3.x catalog to carry across, and that the 3.1 installation can stay up throughout.
- [ ] Gathered the libraries, the rebuild scripts, the form documents and the **source** of any custom C# extension.
- [ ] Established whether there is custom C# at all, and so whether the recompile chapter applies.
- [ ] A 4.0 instance stood up on a port of its own, as a scratch instance, with `Admin` given a password.
- [ ] Library folders **copied**, and the copy passed `dataphor library validate`.
- [ ] Any assembly a library's descriptor lists rebuilt for .NET 10, because registering that library loads it.
- [ ] A script that creates the users, roles, rights and device users exists — written by hand if 3.1 never had one.
- [ ] The rebuild script set runs clean with `--fresh`, and `dataphor catalog verify` reports every object loading.
- [ ] Custom C# extensions rebuilt as SDK-style `net10.0` / `net10.0-windows` projects against the 4.0 assemblies, with third-party components on .NET 10 versions.
- [ ] Every screen the application has opened in the Windows client and behaved.
- [ ] The behavioural pages in *What will have changed under you* read, and the paths they name exercised rather than searched.
- [ ] The rebuild script set treated as a secret wherever it is kept.
