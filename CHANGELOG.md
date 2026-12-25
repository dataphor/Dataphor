# Change log

Every release of Dataphor, newest first. The format is [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the versions are [semantic versioning](https://semver.org/spec/v2.0.0.html).

## How to add an entry

**This file is the short list. [The migration notes](docs/migration-notes.md) are the detailed record.** Every change an application, a deployment script or a custom C# extension can notice already gets an entry there, in the same commit as the change, with a `Look for` cell naming the literal strings to search an application for. An entry here that explained such a change again would be a second copy of it, and one of the two would go stale.

So:

- **One line per entry**, under one of the six headings — Added, Changed, Deprecated, Removed, Fixed, Security — in the `Unreleased` section at the top. Leave out a heading with nothing under it. A released version may end with a seventh, *Known limitations*: what somebody using it could run into, with the way round it.
- **Where the change affects an application, link its migration-notes page** instead of explaining the change. "What broke and what to do about it" is that page's job; "what happened in this release" is this one's.
- **Group by area, not by commit.** `git log` is the per-commit history and this file is not trying to be one.
- A release moves `Unreleased` into a dated version section. [The release checklist](docs/contributing/release-checklist.md) is the step-by-step.

## [Unreleased]

Nothing yet. Changes land here as they are made.

## [4.0.0-preview] - unreleased

The .NET 10 port. Dataphor 3.1 was the last .NET Framework line (last release 2015, last commit October 2019); 4.0 is the same product re-hosted, not a redesign. D4 language semantics, operator signatures, assembly names, namespaces, registered D4 class names, the `.d4l`, `.dfd`, `.dfdx`, `.dnt` and BOP file formats, the wire contracts and the error codes are unchanged on purpose, so that an existing application moves with a short list of changes rather than a rewrite. That list is [the migration notes](docs/migration-notes.md); read those, not this section, before moving an application.

This section's date is filled in when the release is tagged. What it describes is the state of the branch today.

### Added

- The `dataphor` command-line tool: `server`, `d4`, `catalog` and `library` commands over one argument parser, with machine-readable output. The five 3.1 executables remain under their own names and switches. — [Command-line tools](docs/migration-notes/command-line-tools.md)
- A Windows Installer package built by `dotnet build`, per-machine and x64, with a real upgrade, an optional default instance registered as a Windows service, firewall rules and an Event Log source. Instance data under `%ProgramData%` survives upgrade and uninstall, and a 3.x installation is left alone. — [Deployment and hosting](docs/migration-notes/deployment-and-hosting.md)
- A ClickOnce deployment of the Windows client, published by a script rather than a publish profile. — [Deploying the Windows client](docs/users-guide/deploying-the-windows-client.md)
- The licences of every component Dataphor installs that Alphora did not write, installed with the product and with the ClickOnce deployment, and a check that holds that list to what is actually built. — [Deployment and hosting](docs/migration-notes/deployment-and-hosting.md)
- An automated test suite that runs from a clean clone with `dotnet test`, built around the existing D4 coverage scripts, and continuous integration that runs it in both configurations on every push.
- `geography` and `geometry` columns on the SQL Server device, read and written as SQL Server's own bytes. — [Devices and connections](docs/migration-notes/devices-and-connections.md)
- Errors carry the D4 source they came from, for compile errors and run-time errors alike. — [What an error carries](docs/migration-notes/d4-language/what-an-error-carries.md)
- Documentation as Markdown under [`docs/`](docs/README.md), readable on GitHub with no site generator: the three converted books, a per-subsystem architecture set, and the reference pages the server generates from its own catalog.

### Changed

- Everything shipped targets .NET 10 and builds with the `dotnet` CLI alone — one solution, central package management, no Visual Studio requirement, and one version for every assembly set in `Directory.Build.props`. — [Building from source](docs/migration-notes/building-from-source.md), [Extensions: assemblies and the platform](docs/migration-notes/extensions-platform.md)
- The server hosts its endpoints on CoreWCF and clients use the `System.ServiceModel.*` client packages. The contracts and the wire format are unchanged; 4.0 clients and 4.0 servers are upgraded together and are not interoperable with 3.1 binaries. — [Extensions: protocol and hosting](docs/migration-notes/extensions-client-and-protocol.md)
- The catalog store is SQLite by default. A catalog is rebuilt from the application's own scripts rather than migrated. — [Catalog and libraries](docs/migration-notes/catalog-and-libraries.md)
- The SQL Server device is on `Microsoft.Data.SqlClient`, which encrypts and validates server certificates by default where the old driver did neither; a connection built from a 3.1 device definition keeps working because encryption is left off unless the definition asks for it. Text now reaches the server as Unicode. SQL Server 2022 is the supported minimum and 2019 is measured working. — [Devices and connections](docs/migration-notes/devices-and-connections.md)
- The PostgreSQL device, its connection library and its catalog store are on a current Npgsql, replacing a 2009 driver binary. — [Devices and connections](docs/migration-notes/devices-and-connections.md)
- The Windows client and the development environment keep their WinForms screens; the controls .NET 10 removed are replaced in place, and the vendored third-party user-interface binaries are gone. — [Forms and the Windows client](docs/migration-notes/forms-and-the-windows-client.md), [Extensions: the user interface](docs/migration-notes/extensions-user-interface.md)
- The repository is reorganized — product code under `src/`, D4 libraries under `libraries/`, tests under `tests/`, build output under `artifacts/`, and nothing built into a source folder. — [Building from source](docs/migration-notes/building-from-source.md)

### Removed

- The SQL CE catalog store, which has no modern .NET version. — [Catalog and libraries](docs/migration-notes/catalog-and-libraries.md)
- The Silverlight client, the WebForms web client and the browser shell. Anything built on the web client is a separate rewrite. — [Forms and the Windows client](docs/migration-notes/forms-and-the-windows-client.md)
- The devices and connection libraries with no working .NET 10 driver — MySQL, DB2, DB2400, Caché, Linter, Fastore and DataDirect. Oracle, ADO (COM) and SAS are parked under `legacy/` rather than deleted, as are the FHIR, CQF and PHINVADS side projects. — [Devices and connections](docs/migration-notes/devices-and-connections.md)
- The `UseServiceConfiguration` option, which built WCF endpoints from `app.config`. — [Extensions: protocol and hosting](docs/migration-notes/extensions-client-and-protocol.md)
- The vendored WiX 3.5 toolset, the old `Setup/` tree, the DocBook and AsciiDoc documentation sources, and the dead and template projects — about a third of the projects the tree used to carry. — [Building from source](docs/migration-notes/building-from-source.md)

### Fixed

- More than 170 defects found while porting (counted 2026-12-24), the code ones with reproduction tests: catalog and transaction-rollback errors, value-lifetime and stream-ownership bugs, joins, lists and filters that returned wrong rows or left some out, cursor and query-plan faults, device translation faults, and client and user-interface defects. The ones an application can notice are in the migration notes, on the page for the artifact they affect; `git log` has the rest.

### Security

- **Connections can be encrypted, and are not unless you configure it.** An instance that sets `securetransport` and names a certificate serves its connections over TLS to clients whose security mode is `Transport`. An instance that sets `requiresecureconnection` with nothing encrypting its connections now refuses to start, and a client that asks for `Transport` is no longer connected in the clear. The certificate identifies the server; nothing on the connection authenticates the client beyond the Dataphor login. — [Deployment and hosting](docs/migration-notes/deployment-and-hosting.md), [Security posture](docs/users-guide/security-posture.md)
- **Account passwords are stored as salted one-way hashes**, and the device-user and server-link passwords the server must be able to send are sealed under a key belonging to that instance alone. In 3.1 all of them were encrypted with one key compiled into the product. Back up `SecretKey.dat` with the catalog. A password written into a device's own definition is still in the clear, and a library's script still carries its server links' sealed passwords. — [Deployment and hosting](docs/migration-notes/deployment-and-hosting.md), [Security posture](docs/users-guide/security-posture.md)
- **The built-in `Admin` account is still created with no password.** The development environment asks for one when it creates an instance, the command line can set one, and a server whose `Admin` has none says so in its log at every start. Set it before anything else can reach the instance. — [Deployment and hosting](docs/migration-notes/deployment-and-hosting.md)

### Known limitations

Several of these were in 3.1 as well.

**Data and queries**

- `drop type` also deletes, with its rows, a table that has a key on the type. A drop that is refused, caught and then committed inside a transaction can leave the type and its tables unreadable. Drop the tables first.
- Replacing a table's only key in one `alter table` statement is refused. Create the new key in one statement and drop the old one in the next. If a program catches the refusal and commits, the table can no longer be read.
- A list written with `browse by` also leaves out rows that have no value in a key column the engine added to its order, such as the rows of an outer join with no match.
- Joining columns of two different types, such as an `Integer` and a `Long`, fails with an internal error; with some application-defined types it leaves out matching rows. Convert one side.
- A lookup by every column of a key, where one of the values is missing, can return the row that has nothing in that column.
- A form cannot open over a table whose key column has a type with its own sort order.
- A view, or an operator while it runs, reads the caller's temporary session table where that has the same name as the table it uses.
- A list that Dataphor filters itself is slow over a large table when it also has a range condition on a column it is not sorted by.
- `EnforcePredicate` on a `return` expression makes every insert and update through it fail. It is off by default.

**Types and operators**

- The server stops when it next opens a catalog holding a type with a representation whose write code reads that same representation, and `alter type` lets a type lose its only representation, after which the type cannot be used or dropped.
- Operators written before a type's generated comparison was replaced go on using the old one, and an exported catalog script leaves out that the generated one was dropped.
- A change to only the tags of an operator takes effect when the server restarts.

**SQL Server and PostgreSQL**

- `Reconcile` creates a table the database does not have and leaves an existing one as it is, whatever the Developer's Guide says. `DeviceReconciliationScript` returns the statements to review and run.
- With both sides as the master, `Reconcile` reports an error for a table that Dataphor itself created.
- Adopting a PostgreSQL database brings in its tables and not its foreign keys. Declare the references in D4.
- Where Dataphor chose the key of an adopted table, a column added to that table in the database afterwards can make the key untrue.

**Permissions**

- The REST and JSON operators of `System.Internet` can be used only by an administrator until somebody grants the rights.
- The author of a view can use it to change a table they may only read. An owner's right to their own object cannot be taken away.
- Pointing an existing operator at another registered .NET class does not need the right that creating one with a class does.

**Development environment and documentation**

- *New script* fails with an internal error while the development environment is not connected to a server.
- An error inside a table's constraint names the script that changed the table, with a line number from the one that created it.
- Some pictures in the guides show an older version of the product.
