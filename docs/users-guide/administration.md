# Administering Dataphor

## Summary

This chapter is the administrator's front door. It says what there is to do to get a Dataphor Server installed, configured, reachable, backed up and watched over, in the order an administrator first meets each decision, and sends you to the chapter that holds the detail of each step.

Most of that detail is in other chapters, and this one deliberately does not repeat it. Two subjects have no other home and are written out here: the **ports** an instance and a machine serve and what the installer does and does not open in the firewall, and **backup and restore**, where guessing produces a backup that silently restores a catalog missing its most recent writes.

## The administrator's path

**Install the product.** One per-machine installer puts the server, the development environment, the Windows client and this documentation under `%ProgramFiles%`. What it installs, what it registers and what it leaves alone is [Installing Dataphor](installing-dataphor.md).

**Create or adjust an instance.** An *instance* is one named server with its own port, its own catalog and its own data folder; one machine can run several of them from one set of binaries. The installer registers a Windows service for the default instance, `Dataphor`, but writes no instance settings itself: a server started for an instance the machine's list does not hold **adds** an entry for it with default settings and saves the list, which is how a first start produces a working instance with no configuration at all. The same behaviour means a mistyped instance name leaves an unwanted entry behind rather than being refused. Every setting an instance has, what it defaults to and when to change it is [Instance Configuration](dataphor-service.md#instance-configuration); adding a second instance is [Installing Multiple Instances](dataphor-service.md#installing-multiple-instances).

**Decide how the server runs.** Three ways, and they are not a choice made once — the same program serves all three. As a **Windows service**, which is what the installer registers for the default instance and what a production deployment normally uses: [Dataphor Service](dataphor-service.md), plus `dataphor server install`, `start` and `stop` in [Command-Line Tools](command-line-tools.md#hosting-and-managing-instances) for any other instance. At a **console**, with `dataphor server run` or `DAEServer.exe`, which is how a configuration is tried out and how a rebuild is run against a stopped deployment. Or **inside a program of its own** — the Windows client or the development environment opening an in-process alias, or a host application a site wrote itself. Which of the three is running a *new* instance's first start decides whether its administrator account can be given a password as the instance is created, because only that start can: a console run and the development environment creating a local instance of its own both ask a person, and a service start has nobody to ask, so an instance a service created starts life with no administrator password. The **Give `Admin` a password** step below says what to do in each case.

**Open the ports.** An instance serves clients on a port of its own, and the machine has one shared discovery port. The installer opens the firewall for the service and for nothing else. See [Ports and firewall](#ports-and-firewall) below.

**Give `Admin` a password.** The built-in `Admin` account is created with **no password** when an instance's catalog is first created, and no right can ever be revoked from it, so an instance nobody has given it a password accepts a full-rights login from anyone who can reach its port. The server says so in its own log at every start until there is one. Run `dataphor server set-admin-password --instance <name>` against the stopped instance, execute `SetPassword('Admin', '<the password>')` against the running one, or edit the `Admin` user in the development environment's Manage Users form. An instance being *created* by a console run or by the development environment is asked for one instead, as it is created, which is the only moment a password can be put on the account as it is made. The rights model is [Security](security.md); what this release does and does not protect, with the administrator's checklist that goes with it, is [Security Posture](security-posture.md#what-an-administrator-can-do-today).

**Register the application's libraries and rebuild its catalog.** A Dataphor application is D4 libraries plus the scripts that create its roles, rights, users, device users, tables and views. Dataphor 4.0 does not convert a 3.x catalog: a new instance starts with an empty catalog and the application's own scripts populate it, which is the same thing a deployment has always done as routine maintenance. `dataphor catalog rebuild` is that workflow from a command line, with every option that decides what it does, in [Rebuilding, exporting and checking a catalog](command-line-tools.md#rebuilding-exporting-and-checking-a-catalog). `dataphor catalog verify` asks the server for every object it holds, so an object that no longer loads is found now rather than when a user opens a form.

**Set up a backup.** See [Backup and restore](#backup-and-restore) below. The one thing to read before writing a backup script is that a running instance's catalog is three files rather than one.

**Know where the logs are.** Each instance writes its own log into the `Log` folder of its instance directory: `Dataphor.log` is the current one, and each start rotates the previous ones to `Dataphor1.log` through `Dataphor9.log`. The server also writes its lifecycle messages, and the failures that stop it starting, to the Windows event log named `Dataphor`, under the source `Dataphor Server`. Both are where an answer starts; the symptoms worth recognising are in [Troubleshooting a Dataphor Server](troubleshooting.md).

**Moving a deployment from release 3.x** is the deployment half of the same path: install 4.0 beside the 3.1 installation, which is left exactly where it is and keeps working, and expect no 4.0 service to appear, because the 3.x service already holds the name the installer would register and the installer declines to take over a registration it did not make ([Installing Dataphor](installing-dataphor.md#the-case-where-the-install-finishes-and-no-service-appears) says what to do instead); register an instance with a port of its own, because 3.x and 4.0 both default to 8061 for an instance and 8060 for the listener; and rebuild the instance's catalog from the application's own scripts, because 4.0 neither reads nor converts a 3.x catalog. What an application, a deployment script or a custom C# extension will *notice* about 4.0 is the running record in `docs/migration-notes.md` and the pages beside it under `docs/migration-notes/`, which are in the Dataphor source repository rather than in this installed documentation set. The ordered path through the whole move - the instance, the libraries and form documents, the catalog rebuild, recompiling a custom C# extension, and opening the application's screens - is `docs/migrating-to-4.0.md` in that same repository.

## Ports and firewall

**An instance serves clients on its own TCP port.** An entry that the server or the Service Configuration Utility creates is given **8061**, and every additional instance on a machine needs a port of its own. The setting (`portnumber`) has no default of its own, so an entry written by hand without it is read as port 0, which is not a port a client can be directed to — always give one.

**The machine has one shared discovery port, 8060.** The *listener* is the service that answers "which instances are on this machine, and at what address". There is one per machine, which is why its port is fixed: only the first server to start gets it, and the others record in their logs that the port was already in use, which is normal and harmless. A client looking an instance up by name looks on the port it was configured with, so changing the listener port (`overridelistenerportnumber`) means changing it for every instance and every client on the machine. A machine where no process hosts the listener still serves its instances; clients simply have to be configured with a host and a port directly instead of browsing for a name.

**The installer opens the firewall for the service, with a program rule rather than a port rule.** The installer's Windows Service feature adds one inbound Windows Firewall exception, named **Dataphor Server**, for the executable `bin\DAEService.exe` — not for ports 8060 and 8061. That is deliberate: one process serves both ports, so one program rule covers both, and it keeps covering them after an operator changes an instance's port, where a port rule would silently stop matching and leave a server that nothing can reach. The rule is removed on uninstall, and a machine whose firewall service is disabled or replaced installs without it rather than failing.

**What the rule does not cover is every other way of hosting a server.** It names one executable, so each of these needs an exception of its own, for its own executable:

- a server at a console, from `dataphor server run` or `DAEServer.exe`;
- a server inside a program of the site's own, or inside the Windows client or the development environment opening a non-embedded in-process alias, which binds the instance's port inside *that* program's process and draws Windows's own firewall prompt naming its path;
- a second Windows service registered by `dataphor server install` or `DAEService.exe -i` from a **copy** of the binaries elsewhere on the machine. A second service registered from the installation's own `bin\DAEService.exe` is covered, because the rule is for that file whatever instance it is serving.

A third-party or replacement firewall is not configured at all; add the equivalent rule there by hand.

**Neither port belongs on a network you do not trust.** The listener takes no credentials whatsoever: anything that can reach port 8060 can list the instance names on the machine and get the address of each. Every instance it points at still has to be logged in to — but in this release the connection to an instance is not encrypted either, so the statements, the rows and the login all cross the network unprotected. [Security Posture](security-posture.md) states that in full and says what to do about it.

## Backup and restore

### A running instance's catalog is three files, not one

The default catalog store is SQLite: a file named `DAECatalog.sqlite`, in the `Catalog` folder of the instance directory. It always runs in **write-ahead-logging** mode, so that readers never wait for the one writer, and a `Journal Mode` given in the instance's `catalogstoreconnectionstring` is overridden rather than honoured. While the server runs, that mode keeps two companion files beside the catalog: `DAECatalog.sqlite-wal` and `DAECatalog.sqlite-shm`.

Three rules follow, and the first two are the ones an administrator gets wrong by guessing.

- **Copy or back up the catalog while the server is stopped.** A clean stop folds the `-wal` file back into the catalog and deletes both companions, which is why a stopped instance's catalog is one file. Copying only the `.sqlite` file of a *running* server yields a catalog missing its most recent writes, and that catalog opens without complaining — and copying all three is not a substitute for stopping, because a file-by-file copy of a database that is being written to can catch the three out of step with one another. A backup that has to be taken while the server runs therefore wants something that captures the whole folder as one instant, such as a volume snapshot.
- **The instance's `Catalog` folder must be on a local disk.** Write-ahead logging does not work on a network file system. Point a backup *at* the folder across the network by all means; do not put the folder itself there.
- **Back up the whole instance folder**, not only `Catalog`. What else is in it is below.

### The rebuild script set is the real backup of a catalog

A Dataphor catalog is built by registering libraries and running D4 scripts, and a deployment rebuilds it from those scripts as routine maintenance. **That script set, kept with the application, is the backup that matters**; the catalog file is a convenience that saves the rebuild. [`dataphor catalog rebuild`](command-line-tools.md#dataphor-catalog-rebuild) runs the set, and `dataphor catalog export` writes parts of an existing catalog back out as D4, in the form `rebuild` runs.

What makes this worth checking rather than assuming is that part of a catalog exists **only** in the store and in no library: **users, roles, rights and their assignments, and device users with their external passwords**, together with the instance's own server settings. Nothing recreates those unless the application's scripts do. A rebuild script set that does not create them restores a schema nobody can log in to, whose devices cannot reach their back ends.

Such a script carries passwords — in plain text in the file, and in the recoverable form the catalog store keeps — so treat a rebuild script set that creates users as a secret, and restrict it as you would the catalog itself.

### What else is in an instance's folder

Everything the instance writes of its own is under one folder, and the catalog is one of four things in it:

| Folder | What is in it |
|---|---|
| `Catalog\` | The catalog store file, as above |
| `LibraryData\` | The documents device — the form documents and other library documents an application saved through the server |
| `Data\` | The tables a `SimpleDevice` holds |
| `Log\` | The instance's own logs: `Dataphor.log` and up to nine rotations |

Two things an instance depends on are outside that folder. The **library directory** — normally the installation's own `Libraries` folder — holds the registered libraries, and a running server writes into it: it creates folders there and can rewrite library descriptors. So it is worth a copy, even though an application's own libraries should also exist in whatever the application is built from. And the data of any table held by a **device that federates a back-end database** is in that database and not here: it is backed up with that server's own tools, and a catalog restored out of step with it will not match.

### Where the instance's folder actually is

Do not assume `%ProgramData%`. The default is a folder named after the instance beside the machine's instance list, normally `%ProgramData%\Alphora\Dataphor\4\Instances\<instance name>` — but an instance can be given an `instancedirectory` of its own, on another volume for example, and the environment variable `DATAPHOR_INSTANCE_DIRECTORY` moves the instance list and every default instance folder below it together.

So read the instance's own setting rather than writing a path into a backup script:

```
dataphor server list
```

The `instance directory` field reports that setting, and `(default)` means the folder named after the instance beside the instance list; [Instance Configuration](dataphor-service.md#instance-configuration) says where that list is and how `DATAPHOR_INSTANCE_DIRECTORY` moves it. `dataphor server list --output json` reports the same fields for a script.

### Restoring

With the server stopped, put the instance folder back as it was and start the server. There is nothing to import and no version to reconcile: the server reads the catalog store it is pointed at. Two things to know. A catalog restored into an installation of a *different* release is not supported — the catalog store is the engine's own and nothing converts one between releases. And every client that was connected must be restarted, for the same reason it must be after a rebuild: a client holds a cached catalog, and object identifiers from a different catalog mean something else.

### An instance whose catalog is not SQLite

Everything above about three files, local disks and stopped servers is **specific to the SQLite store**, which is the default and the recommendation for every deployment that does not specifically need something else. An instance whose `catalogstoreclassname` names the SQL Server or the PostgreSQL store keeps its catalog in a database on a database server instead: **back that up with that server's own tools**, on that server's own schedule, and do not go looking for catalog files in the instance folder. The rest of the instance folder — `LibraryData`, `Data` and `Log` — is still there and still wants backing up. The two stores, their connection strings and what each one does differently are under the catalog store settings in [Instance Configuration](dataphor-service.md#instance-configuration).

One consequence worth planning for: `dataphor catalog rebuild --fresh`, which empties a catalog before rebuilding it, **only works where the catalog is a file** — and only beside `--in-process`, so it runs against a stopped instance rather than a running one. For the other two stores, empty the database by hand or point the instance at a fresh one, and run the rebuild without `--fresh`.
