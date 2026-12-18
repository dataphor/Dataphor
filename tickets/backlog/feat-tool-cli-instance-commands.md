description: Let an administrator create, change and remove a server instance from the command line, which today needs either the Windows tray tool — which only works from an elevated session and does nothing visible without one — or the Windows development environment.
prereq: tool-cli-server-commands
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/ServerCommands.cs, src/engine/Server/Server/InstanceManager.cs, src/engine/Server/Server/ServerConfiguration.cs, docs/users-guide/dataphor-service.md
difficulty: medium
tradeoffs: A server started with an unknown instance name creates a default entry for itself, so most deployments never need to create one by hand, and the entry is a small configuration file an administrator can edit — so the real gain is a scriptable installation rather than a capability nobody has.
----
## What is missing

An instance is a named server configuration: its port, whether it answers the discovery listener, where its libraries are, where its data goes, and which catalog store it uses. The machine's instances live in one file, `ServerConfigurations.config`, under the common application data folder.

Three programs can create or change an entry in that file today:

- **the tray configuration utility** (`DAEConfigUtil`), which is a Windows Forms program that needs an elevated session and, unelevated, shows a message box and then neither a tray icon nor a window — recorded as `bug-config-utility-needs-elevation`;
- **the development environment** (Dataphoria), a Windows desktop program;
- **a text editor**, editing the file by hand.

WS10's stated objective is that *administration and development do not require Dataphoria or hand-edited configuration files*. The new command-line tool's `server` verbs cover running an instance and managing its Windows service, and `server list` reads the instance list — but nothing writes it. So the one administrative task that still needs a desktop program or a text editor is the first one an installation performs.

## What it would be

Three verbs beside the six the `server` group already has:

- **add** — create an entry: a name, and the settings worth setting at creation (port, whether it listens, the listener port override, library directories, instance directory, catalog store class and its connection string). Refuse a name that already exists unless asked to replace it.
- **set** — change named settings of an existing entry.
- **remove** — delete an entry. It must say clearly that this removes the *configuration* and leaves the instance's data folder and catalog where they are, because an administrator will assume otherwise.

And a **show** verb, which is `list` for one instance with every setting spelled out, would fall out of the same work. That verb is also where the two settings `server list` deliberately leaves out of both its output formats belong (noted by the review of `tool-cli-server-commands`, 2026-11-30): the catalog store connection string, which can carry a password and so must not be in a listing an operator pastes into a support request, and the per-device property values, which are a list and do not fit a field of a row. A `show` of one named instance is asked for deliberately, so it can carry both — the connection string behind a switch of its own, so that the credential is never printed by accident.

## What the person doing this will meet

- **Writing that file rewrites it whole.** `InstanceManager.SaveConfiguration` replaces the loaded list and writes the file; it does not merge. Two programs changing instances at once — the tray tool open while a script runs — lose one of the changes. There is no locking today and nothing in the product notices. Whether this ticket adds any is a decision; at minimum it should not make the window wider than it already is.
- **What the file contains depends on default values.** Four settings carry explicit defaults and the serializer omits a property whose value equals its default, so the file an operator sees changes shape with those attributes. The note on `ServerConfiguration` says the user guide's instance-configuration section documents exactly that and must be amended in the same change as any alteration to them.
- **An instance directory is created on demand, and a library directory is written into.** A running server creates folders in its library directory and may rewrite library descriptors there, so an `add` that defaults a library directory to the installation's own `Libraries` folder is pointing a future server at the installed files. That is what the existing default does, and it is worth a warning in the help text rather than a different default.
- **It must respect the redirection.** `DATAPHOR_INSTANCE_DIRECTORY` names the folder the instance list lives in; every one of these verbs has to go through the same resolution the rest of the product uses, so that a test or a private deployment can point them somewhere harmless. Note that reading the folder does not create it and asking for it does — so which accessor a verb reaches through decides whether a `show` of a non-existent list leaves a folder behind.
- **An elevated session is probably still needed**, for the ordinary case: the default folder is under the machine's common application data path. The difference from the tray tool is that a command-line program reports the permission error and exits, instead of showing a message box nothing will close.

## Why it is in the backlog rather than in WS10's committed set

The plan's command table for the tool names six `server` verbs and these are not among them, so filing them as committed work would be widening the plan rather than implementing it. The case for them is the objective sentence quoted above, and the practical case is a scripted installation — which is also WS9's concern (`installer-msi`, `installer-service-and-firewall`), and an installer that declares the instance itself may make these verbs unnecessary. Settle that before promoting this.

## Arm appended by `security-transport-design` (2026-12-02)

The transport-security design proposes **five new instance settings** - `securetransport`, `certificatestorelocation`, `certificatestorename`, `certificatethumbprint`, `certificatesubjectname` - which the `add`, `set` and `show` verbs above would have to cover, and which arrive in `security-transport-instance-configuration`. Two consequences for this ticket when it is worked. The `show` verb's reason for existing grows: a certificate's thumbprint and subject are exactly what an operator needs to read back when a server refuses to start because its certificate cannot be loaded, which is the new failure mode that design introduces. And none of the five carries a secret, so unlike the catalog store connection string they need no switch of their own to print - which is itself a reason the design chose a certificate store over a certificate file with a password. The design was signed off by the owner on 2026-12-17; the settings arrive with the `security-transport` chain in `tickets/implement/`.

## Arm appended by `security-admin-default` (2026-12-17)

The owner's Option A decision for `security-admin-default` makes every program that creates an instance **and its catalog** for a person offer an administrator password as it creates it, and makes every program that creates only an instance-list entry say instead that the account will have no password until someone sets one. An `add` verb here is the second kind: it writes an entry, and the first start of that instance's server creates the catalog. So `add` owes the same sentence the instance dialog gets in `security-admin-default` - that the new instance's built-in `Admin` account is created with no password on its first start, that the instance warns about it in its own log at every start, and that `dataphor server set-admin-password` sets one. It owes no `--admin-password` switch of its own: there would be nothing to apply it to, and writing it into the instance list is the plaintext-in-a-world-readable-file option that decision declined. `dataphor server run` and `dataphor server set-admin-password` are where the password switches live (`security-admin-password-cli`).
