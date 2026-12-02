description: There is nothing that tells the person who installs Dataphor and keeps it running what to do - installation, which ports to open, how to back the catalog up, and what to check when a server misbehaves are scattered across five other chapters or recorded only in the project's own notes. Write the administration chapters the product is missing.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/users-guide/administration.md, docs/users-guide/installing-dataphor.md, docs/users-guide/troubleshooting.md, docs/users-guide/README.md, docs/README.md, docs/modernization-plan.md, installer/image/docs-README.md
difficulty: medium
----
# Administration chapters for the User's Guide

## What this is

The product has no guide for the administrator - the person who installs it, decides which ports to open, backs it up, and is called when a server stops answering. Seven subjects were named for such a guide: installation, instance configuration, running as a service, ports and firewall, backup, rebuilding a catalog from scripts, and moving an application from release 3.x. Three of the seven are already written and good, in other chapters. Four are written nowhere, and two of those are facts an administrator will get wrong by guessing.

This ticket writes the missing four and gives the seven one front door.

## Where it goes, and why not `docs/admin/`

**The administration material belongs in the User's Guide, and these chapters go in `docs/users-guide/`.** The plan's repository layout names a `docs/admin/` folder, and the plan has already corrected that guess once: the paragraph introducing WS11's targets says of its own `docs/admin/security.md` that "the path the plan guessed ... was from before the documentation suite was read: there is no administrator guide, and the administration material is in the User's Guide", and `security-threat-model-doc` duly landed its page as `docs/users-guide/security-posture.md`. The same reasoning applies here with more force, because the chapters this ticket writes have to sit beside `dataphor-service.md`, `command-line-tools.md` and `security.md` to be usable at all - they are a path through those chapters as much as they are new text.

There is a second, harder reason. The install image ships `docs\users-guide\`, `docs\developers-guide\`, `docs\reference\`, `docs\images\`, the glossary and the bibliography, by folder glob, and ships nothing else from `docs/`; a new `docs/admin/` folder would not be installed until someone added it to `installer/image/InstallImage.csproj` and to the shipped index. A chapter in the User's Guide is installed the moment it is written, with no build change. **Make no change to `InstallImage.csproj` in this ticket** - if one appears to be needed, something has gone wrong with the page locations.

So: correct the plan in the same commit, the way the WS11 paragraph does. Two places name `admin/` - the `admin/` row of the repository-layout tree, and the `docs-admin-guide` row of the WS8 work-item table. Say in each that the administration material is in the User's Guide and name the chapters, with the same one-clause reason. Do not delete the WS8 row; mark it done the way the other finished rows in that table are marked.

## What is already written, and must be linked rather than rewritten

Three of the seven subjects are done, in detail, and a second copy of any of them would rot:

- **Instance configuration** - the *Instance Configuration* section of `docs/users-guide/dataphor-service.md`: where `ServerConfigurations.config` lives, when it is read and written, every setting with its default, device settings, a worked example, and what happens to a file an earlier release wrote. Also, in the same chapter, registering the service by hand, running several instances, uninstalling, and the Service Configuration Utility.
- **Rebuilding a catalog from scripts** - the *Rebuilding, exporting and checking a catalog* section of `docs/users-guide/command-line-tools.md`: `dataphor catalog rebuild` with every option that decides what it does, what `--fresh` destroys and the three cases it refuses, and the two things to do around a rebuild. That chapter also holds `dataphor server install`, `start`, `stop` and `list`.
- **Security** - `docs/users-guide/security.md` for the rights model and `docs/users-guide/security-posture.md` for what this release does and does not protect, including the `Admin` account that is created with no password and the unsecured transport, each with its remedy. **Restate neither.** Three decisions still open to the owner will amend that page when they are settled, and a paraphrase here would be the copy that goes stale.

## The three chapters to write

### `administration.md` - "Administering Dataphor"

The front door, and the only chapter that knows the whole shape. What an administrator does, in the order they first do it, each step a paragraph that says what the decision is and sends the reader to the chapter that holds the detail: install the product; create or adjust an instance; decide how the server runs (as a service, at a console, or hosted by a program of its own); open the ports; give `Admin` a password; register the application's libraries and rebuild its catalog; set up a backup; know where the logs are.

Two subjects have no home anywhere else and are written out here as sections of their own.

**Ports and firewall.** An instance serves clients on its own TCP port, 8061 in an entry the server or the configuration utility creates, and every additional instance on a machine needs a port of its own. The *listener* - the service that answers "which instances are on this machine, and at what address" - is one per machine on port 8060, and a client looking an instance up by name looks on the port it was configured with. The MSI's service feature adds one firewall exception, and it is a **program** rule for `bin\DAEService.exe` rather than a port rule, deliberately: one process serves both ports, so one program rule covers both and keeps covering them after an operator changes an instance's port, where a port rule would silently stop matching and leave a server nothing can reach. Say what that rule does **not** cover - any other way of hosting a server: `dataphor server run` at a console, a second service registered by `dataphor server install`, or a program of the site's own that hosts a server - each of which needs its own exception for its own executable. And say plainly that the listener takes no credentials at all, so neither port belongs on a network you do not trust, with the pointer to `security-posture.md`.

**Backup and restore**, as a `## Backup and restore` section so that it can be linked and found by name. The facts below are recorded today only in the project's own notes and architecture pages, neither of which is installed with the product, and an administrator who guesses will get two of them wrong.

- The catalog is **three files, not one**. The SQLite catalog store always runs in write-ahead-logging mode - a `Journal Mode` given in `catalogstoreconnectionstring` is overridden - so while the server runs, `DAECatalog.sqlite-wal` and `DAECatalog.sqlite-shm` sit beside `DAECatalog.sqlite` in the instance's `Catalog` folder.
- Therefore **copy or back up the catalog only while the server is stopped**, or copy all three files together. A clean stop folds the `-wal` file back into the catalog and deletes both companions; copying just the `.sqlite` file of a running server yields a catalog missing its most recent writes, and it will open without complaining.
- Therefore the instance's `Catalog` folder **must be on a local disk**. Write-ahead logging does not work on a network file system.
- **These three facts are specific to the SQLite store**, which is the default and the recommendation. An instance whose `catalogstoreclassname` names the SQL Server or PostgreSQL store keeps its catalog in a database on a server and is backed up with that server's own tools; say so, rather than leaving an administrator of one of those to follow file advice.
- **The rebuild script set is the real backup of a catalog**, and the catalog file is a convenience. Point at the rebuild section, and say what lives *only* in the store and so only in whatever script creates it: users, roles, rights and device users.
- Back up the **instance's whole folder**, not just the catalog: `LibraryData` (the documents device, which holds form documents an application saved), `Data` (`SimpleDevice` tables) and the logs are beside it. And do not assume the folder is under `%ProgramData%`: an instance can be given an `instancedirectory` of its own, and `DATAPHOR_INSTANCE_DIRECTORY` moves the lot, so say to read the real path from `dataphor server list` rather than printing one path as though it were the answer.

### `installing-dataphor.md` - "Installing Dataphor"

Nothing documents the installer. Everything below is already measured and recorded in the plan's WS9 work-item rows (`installer-publish-profiles`, `installer-msi`, `installer-service-and-firewall`, `installer-clickonce-client`) and in `docs/architecture/on-disk.md`; this chapter is the administrator-facing statement of it, not new investigation.

What the package is (one per-machine x64 MSI) and what it installs: the install folder `%ProgramFiles%\Alphora\Dataphor 4\` with `bin\`, `Libraries\` and `docs\` under it, and the folder it chose written to `HKLM\Software\Alphora\Dataphor\4`, value `InstallFolder`, which is where a deployment script should read it from. That the product is a self-contained publish, so the machine needs no .NET runtime installed first. The four features - Server, which cannot be deselected, with Dataphoria, Windows Client and Documentation under it - and what each one puts on the machine.

What the Server feature does besides copy files: registers the default instance as the Windows service `Alphora Dataphor (Dataphor)`, automatic start, running as LocalSystem; adds the firewall exception above; and creates the `Dataphor Server` event source in the `Dataphor` log. **And the case an administrator will meet and not understand:** on a machine where a service already holds that name and no 4.0 is installed, the service feature is not offered, so that the package can never take over a registration it did not make and an upgrade or a repair is never turned into a silent service removal. The visible effect is that the install finishes and no service appears; the remedy is `dataphor server install`, in the command-line tools chapter. Say both.

Side by side with release 3.x, and upgrades: a 3.x installation is left where it is and keeps working, because the install folder carries the major version and the instance folders do too. A 4.0 install does not convert a 3.x catalog and does not read one - a new instance starts with an empty catalog that the application's own rebuild scripts populate. An upgrade from an earlier 4.0 is a clean remove-then-install of the program files. **Instance data under `%ProgramData%\Alphora\Dataphor\4` is never removed by an upgrade or an uninstall** - which is the thing an administrator most needs to be told, in both directions: nothing is lost, and nothing is cleaned up either, so a machine that is finished with Dataphor has a folder to delete by hand.

Finally, the two ways to install that are not the MSI, each one line and a link: the Windows client published for ClickOnce, which `docs/users-guide/deploying-the-windows-client.md` covers in full, and registering a server by hand, which `dataphor-service.md` covers.

### `troubleshooting.md` - "Troubleshooting a Dataphor Server"

A short chapter of "what you see, what it means, what to do", written for someone who has a symptom rather than a subject. It is not a second copy of the per-problem table that already sits at the end of `dataphor-service.md` for the configuration utility; link that, and cover the server. At least these:

- **A statement that changes the catalog fails with error 130103.** The message is "The catalog store is locked by another session's open transaction and did not become available within *n* seconds". What it means in practice: another session is holding an open transaction that has changed the catalog. `BusyTimeout` is set in `catalogstoreconnectionstring` and defaults to 30 seconds, written for example as `Data Source=%CatalogPath%\DAECatalog.sqlite;BusyTimeout=60000`. Retry first; then find the session with the long transaction and end it. And the case that looks identical and is not: the wait is a sleep-and-retry rather than a fair queue, so sustained concurrent schema changes alone can starve a session past the timeout with no long transaction anywhere - one 3.8-second wait was measured to span 100 other acquisitions of the same lock - and the answer there is to raise `BusyTimeout`.
- **Every session's catalog changes are blocked and no session looks busy.** A session whose client process disappeared while its transaction held the catalog write lock keeps that lock until the server reclaims the connection. What holds a connection open is the client's keep-alive ping and nothing else - not the network channel, which the client rebuilds silently after a fault - so a client that has stopped pinging is let go between 300 and 375 seconds later, and its transaction is rolled back then. So: wait about six minutes before concluding the server is wedged.
- **The service will not start, or starts and answers nothing.** Where the server writes its own log (the instance's `Log` folder) and the Windows event log `Dataphor`, source `Dataphor Server`; the port already in use; a library directory the service account cannot write to - a running server writes into its library directory.
- **A client cannot find an instance by name.** The listener answers out of `ServerConfigurations.config`, not out of the set of running servers, so an instance is listed whether or not a server for it is running and the port given is the one recorded in the entry. A mistyped `--instance` is not refused: the server creates an entry for it on port 8061, so check `dataphor server list`.
- **Clients behave strangely after a catalog rebuild.** A rebuilt catalog numbers its objects from the beginning, so a client connected across the rebuild holds a cached catalog whose identifiers now mean something else. Everything that was connected must be restarted.
- **The Service Configuration Utility shows one error box and then nothing.** It needs an elevated session, and without one it leaves a process behind with no window that has to be ended by hand. State the current behaviour and the remedy - start it elevated. This is open defect `bug-config-utility-needs-elevation` in `tickets/backlog/`: **describe what the program does today and promise nothing about a fix**, so that the chapter is not wrong either before or after that ticket lands.

## The constraint that will catch you out

**A page under `docs/users-guide/` is installed with the product, and may not link to a document that is not.** The installed set is the three guides, `images`, the glossary and the bibliography; `docs/architecture/`, `docs/migration-notes*`, `docs/modernization-plan*`, `docs/contributing/`, `AGENTS.md` and `docs/README.md` are all outside it, and the installer's build runs the link checker over the built image's `docs\` folder, so a link that leaves the set fails that build. `installer-msi` had to repair ten such links in six pages; do not add more.

Several facts these chapters need are recorded in exactly those excluded documents - `docs/architecture/catalog-and-store.md` for the lock timings, `docs/architecture/on-disk.md` for the installed layout, `docs/migration-notes/deployment-and-hosting.md` for the write-ahead-logging and `BusyTimeout` entries. **Restate the fact; cite the document by path in prose where a reader would want the source; do not link it.** That is the convention the shipped pages already follow, and `installer/image/InstallImage.csproj` records the reason beside its folder list.

Related: do **not** link forward to the application migration guide. That page does not exist yet - `docs-migration-guide-custom-code` writes it next and adds the back-link from `administration.md` in its own commit. Where these chapters need to say something about moving from 3.x, say the deployment half (install beside 3.1, new instance, empty catalog, rebuild from the application's own scripts) and name `docs/migration-notes.md` by path as the record of what an application will notice.

## Edge cases & interactions

| Case | How it is covered, and how that is checked |
|---|---|
| A shipped page links out of the shipped set | The chapters cite excluded documents by path and link none of them. Checked by building the install image and running the link checker over its `docs\` folder, as the installer's build does |
| A link anywhere under `docs/` points at nothing | `python tools/docs-link-check/check_links.py docs` reports 0 errors. This is a CI gate; it must stay clean |
| The indexes drift apart | `docs/users-guide/README.md` carries the chapter list **twice** - a numbered list and a described list below it - plus a sentence saying "The first seven chapters are intended to be read by Dataphor developers and administrators"; all three need updating. `docs/README.md` carries the same tree under *User's Guide*. `installer/image/docs-README.md` describes the User's Guide in one sentence that should now mention administration. Checked by reading all four against each other |
| Chapter order | Installation comes before Dataphor Service in both indexes; an administrator meets them in that order |
| The plan still says `docs/admin/` | Both places corrected in this commit, with the reason, as the WS11 target paragraph does for `docs/admin/security.md` |
| An instance whose catalog is not SQLite | The backup section says which of its facts are SQLite-only and what an administrator of the SQL Server or PostgreSQL store does instead. By inspection |
| An instance not under `%ProgramData%` | The backup section tells the reader to read the instance's real path from `dataphor server list` rather than printing one. By inspection |
| A 3.1 service already registered | The installation chapter says the service feature is withheld, why, and that `dataphor server install` is the route. By inspection |
| Word limits | `tools/docs-size-check` gates only the architecture and migration-notes sets, so these pages are uncapped. Run `python tools/docs-size-check/check_size.py` anyway - it must stay clean - and keep each chapter to roughly the length of its neighbours rather than growing a second `dataphor-service.md` |
| Security claims | Not restated. `security.md` and `security-posture.md` are linked, and three open owner decisions will amend the latter |
| The public repository | No customer name, path, schema or library name in any example. Use the generic shapes the existing chapters use |

## No new automated test

These are documentation pages: there is no behaviour to characterize, and the project's testing rule asks for a characterization test where a subsystem's behaviour is ported or changed, which this ticket does not touch. The checks that stand in for one are the two documentation checkers and the image link check named above - run all three and name them in the handoff. Do not add a test that asserts prose.

## TODO

- Read `docs/users-guide/dataphor-service.md`, `docs/users-guide/command-line-tools.md`, `docs/architecture/on-disk.md`, `docs/architecture/catalog-and-store.md`, `docs/migration-notes/deployment-and-hosting.md` and the WS9 work-item rows of `docs/modernization-plan.md`, so that every fact below is restated from the record rather than re-derived.
- Write `docs/users-guide/administration.md`: the administrator's path through the existing chapters, plus the *Ports and firewall* and *Backup and restore* sections.
- Write `docs/users-guide/installing-dataphor.md`: the package, the install folder and registry value, the four features, what the Server feature registers, the withheld-service case, side-by-side with 3.x, upgrade and uninstall behaviour, and the two non-MSI routes.
- Write `docs/users-guide/troubleshooting.md`: the symptoms above, each with what it means and what to do.
- Update `docs/users-guide/README.md` - both chapter lists and the "first seven chapters" sentence.
- Update `docs/README.md`'s User's Guide tree.
- Update `installer/image/docs-README.md`'s one-sentence User's Guide description so the shipped index mentions administration.
- Correct `docs/modernization-plan.md` in two places: the `admin/` row of the repository-layout tree and the `docs-admin-guide` row of the WS8 table. Mark the row done as the other finished rows are marked.
- Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py`; both clean.
- Build the install image and run the link checker over its `docs\` folder, to prove no shipped page leaves the shipped set. Name the command used in the handoff.
