# Change log

Every release of Dataphor, newest first. The format is [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the versions are [semantic versioning](https://semver.org/spec/v2.0.0.html).

## How to add an entry

**This file is the short list. [The migration notes](docs/migration-notes.md) are the detailed record.** Every change an application, a deployment script or a custom C# extension can notice already gets an entry there, in the same commit as the change, with a `Look for` cell naming the literal strings to search an application for. An entry here that explained such a change again would be a second copy of it, and one of the two would go stale.

So:

- **One line per entry**, under one of the six headings — Added, Changed, Deprecated, Removed, Fixed, Security — in the `Unreleased` section at the top. Leave out a heading with nothing under it.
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

- 66 defects found while porting (counted 2026-12-01), each with a reproduction test: catalog and transaction-rollback errors, value-lifetime and stream-ownership bugs, cursor and query-plan faults, device translation faults, and client and user-interface defects. The ones an application can notice are in the migration notes, on the page for the artifact they affect; `git log` has the rest.

### Security

- **4.0 provides no transport security.** The connection a client and a server build is unencrypted and unauthenticated at the transport level, and the product's own secured-connection settings do not change that. A client whose security mode is `Transport` — a connection alias's, or an extension that builds a client itself — is now **refused**, where it used to connect unencrypted in silence; an instance's `requiresecureconnection` and a D4 server link's `UseSecureConnection` tags are still accepted, still mean what they say and still reach no binding, and the server logs a warning naming them. Deploy a 4.0 instance only on a network you trust, or host it from a program of your own that supplies a binding with transport security. Transport security of the product's own is designed and implemented after this release. — [Extensions: protocol and hosting](docs/migration-notes/extensions-client-and-protocol.md), [Deployment and hosting](docs/migration-notes/deployment-and-hosting.md), [D4 language](docs/migration-notes/d4-language.md)
- **Passwords are stored as 3.1 stored them**: user and device-user passwords are encrypted with a key compiled into the assemblies, so anyone holding the binaries can decrypt a stored password. The built-in `Admin` user still has an empty password by default. Replacing both is work after this release.
