# Migration notes: 3.1 → 4.0

A running list of every change that an existing application, a deployment or a custom C# extension can notice when moving from Dataphor 3.1 (.NET Framework) to 4.0 (.NET 10). It exists so that moving an application later is a checklist, not an investigation. The ordered path through it is [Migrating an application to Dataphor 4.0](migrating-to-4.0.md), which says what to do in the order to do it and sends a reader to the pages below at each step. **The two documents are for different readers.** This one is the record: written as each change lands, filed by the kind of artifact it affects, and read by searching it for what an application actually contains. The guide is the plan: read once, front to back, by someone with an application in front of them, and it links these pages rather than restating any entry - so a change that lands with its own note here owes that page nothing.

**This page is the index.** The entries are on the pages listed below, one page per kind of thing an application contains.

## How to run a pass over an application

1. Pick the pages for the artifacts the application actually has — D4 libraries, a catalog rebuild script, form documents, custom C# extensions, a deployment of its own, a build of its own.
2. `grep` those artifacts for the `Look for` terms of the entries on each page picked. That cell holds the literal strings an application would contain if the change affects it; where a change has no such string it says `nothing literal - <how to tell instead>` and names what to go on instead.
3. Read the entries a search hits, and do what their `What to do` cell says.

**An entry sits on exactly one page.** A change touching two artifacts — a D4 class name that a removed C# type was registered under, say — is filed under the artifact an application is likelier to be searched for, so a pass may need a second page's terms. Where an entry points at an entry on another page, it links that page.

## The pages

- [D4 language](migration-notes/d4-language.md): statements, expressions, operator signatures, registered D4 class names, error codes.
  - [Printed and scripted D4](migration-notes/d4-language/printed-and-scripted-d4.md): the D4 the server writes out rather than runs.
  - [Defaults, checks and handlers](migration-notes/d4-language/defaults-checks-and-handlers.md): a column's or a table's default, check and handler, and what a running form is told about them.
  - [D4 server links](migration-notes/d4-language/server-links.md): a connection to another Dataphor server, its settings and its link users.
  - [Prepared plans and the plan cache](migration-notes/d4-language/prepared-plans-and-the-plan-cache.md): what a repeated statement, or a plan prepared once and used again, is answered from.
  - [Tables in memory](migration-notes/d4-language/tables-in-memory.md): the order a table on the in-memory device is kept in, the indexes it keeps, and what narrowing or searching it costs.
  - [Keys](migration-notes/d4-language/keys.md): what identifies a row of a table, and how the engine treats a key the application told it not to check.
  - [Comparing and ordering values](migration-notes/d4-language/comparing-and-ordering-values.md): which values the engine can compare and put in order, and what it does with a comparison it has no way of making.
  - [What an error carries](migration-notes/d4-language/what-an-error-carries.md): the source text and details an error reports when it is raised, and what a client program can read out of an error value.
- [D4 transactions and rights](migration-notes/d4-transactions.md): transactions, application transactions, isolation levels, rights, ownership.
- [D4 values](migration-notes/d4-values.md): value lifetime — binary and graphic values, lists, rows, cursors, assignment.
- [Catalog and libraries](migration-notes/catalog-and-libraries.md): `.d4l` descriptors, library registration and upgrade, library assemblies.
  - [The catalog store](migration-notes/catalog-and-libraries/the-catalog-store.md): where a server keeps its catalog - the embedded store, the SQL Server and PostgreSQL stores, and the store's write lock.
  - [Upgrading a library](migration-notes/catalog-and-libraries/upgrading-a-library.md): the upgrade scripts a library ships, and what upgrading a kept catalog in place does with them.
- [Devices and connections](migration-notes/devices-and-connections.md): the SQL Server, PostgreSQL and ODBC devices, the parked ones, what reaches a back end differently.
  - [Operators pushed into a device](migration-notes/devices-and-connections/operators-pushed-into-a-device.md): what a D4 operator answers when the expression holding it is pushed into a SQL device rather than evaluated by the engine.
  - [Positions inside a value](migration-notes/devices-and-connections/positions-inside-a-value.md): where a piece of a value starts and ends, and where one piece of text is found inside another, when the expression doing it is pushed into a SQL device.
  - [Values rendered as text](migration-notes/devices-and-connections/values-rendered-as-text.md): what text a SQL device gives back for a value when the expression that renders it is pushed into the device.
  - [The PostgreSQL device](migration-notes/devices-and-connections/the-postgresql-device.md): the device shipping again, the current driver, the `Time` column, what a value reads back as when it is read as text, the `Guid` conversions, and how a query's rows are read from the server.
  - [Adopting an existing schema](migration-notes/devices-and-connections/adopting-an-existing-schema.md): what a device makes of tables it did not create.
  - [The key an adopted table gets](migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md): what key a device gives a table it did not create, which tables it refuses for want of one, and what a write to such a table does.
  - [The column types a device declares](migration-notes/devices-and-connections/column-types-a-device-declares.md): what column type a device creates for a D4 column, and what an existing table needs.
  - [The column types a device adopts](migration-notes/devices-and-connections/column-types-a-device-adopts.md): what column type of a table a device did not create reaches the table variable, and as what D4 type.
  - [When a statement on a device fails](migration-notes/devices-and-connections/when-a-device-statement-fails.md): what a refused statement on a SQL Server or PostgreSQL device costs the cursor, the connection and the transaction of the session that issued it, and what rolling back an inner transaction undoes.
- [Forms and the Windows client](migration-notes/forms-and-the-windows-client.md): form documents, node behaviour, script actions, the client's own behaviour.
  - [Saving a form in the designer](migration-notes/forms-and-the-windows-client/saving-in-the-designer.md): what a *Save* in the designer writes into a document, and what it no longer writes.
  - [How big an element on a form is](migration-notes/forms-and-the-windows-client/element-sizes.md): the size a form element asks for and the size it is given, and the dots a width declared in characters buys.
  - [Drawing at the display's real resolution](migration-notes/forms-and-the-windows-client/drawing-at-the-real-resolution.md): what the client draws on a display scaled above 100 %, and what a fixed number of dots in a document means.
- [Extensions: the engine](migration-notes/extensions-engine.md): engine, compiler and runtime types an extension builds against.
  - [Value ownership](migration-notes/extensions-engine/value-ownership.md): who owns a value a plan node is handed or hands back.
- [Extensions: the catalog](migration-notes/extensions-catalog.md): the catalog device session, the store abstraction, schema object identity.
- [Extensions: protocol and hosting](migration-notes/extensions-client-and-protocol.md): what a program that *hosts* a server contains.
  - [Client and provider](migration-notes/extensions-client-and-protocol/client-and-provider.md): what a program that *connects* to one contains, the ADO.NET provider included.
- [Extensions: the user interface](migration-notes/extensions-user-interface.md): the controls, the Frontend client, the development environment's public surface.
  - [Drawing at the display's resolution](migration-notes/extensions-user-interface/resolution-and-dots.md): what is drawn at the display's own dots rather than at 96 per inch, and the members whose sizes moved with it.
  - [The menu and toolbar classes](migration-notes/extensions-user-interface/menus-and-toolbars.md): the menu, toolbar and status bar classes that throw on .NET 10, what replaced them, and the members whose types changed.
  - [The design-time dialogs](migration-notes/extensions-user-interface/design-time-dialogs.md): the dialogs the property grid opens over a derived form's definitions and metadata, and the two keys they answer.
- [Extensions: assemblies and the platform](migration-notes/extensions-platform.md): assembly names and versions, .NET APIs that are gone or throw, package versions.
- [Deployment and hosting](migration-notes/deployment-and-hosting.md): the host executables and the Windows service, instance folders and settings, ports.
  - [Installing Dataphor and registering the service](migration-notes/deployment-and-hosting/installing-and-the-service.md): what an installation and a Windows service registration contain.
  - [The host executables](migration-notes/deployment-and-hosting/the-host-executables.md): what the two programs that host a server are - one program under two names, how a console host is stopped, the configuration files they no longer have, and the garbage collector they run with.
- [Command-line tools](migration-notes/command-line-tools.md): the `dataphor` tool's commands and the four 3.1 executables.
- [Building from source](migration-notes/building-from-source.md): the repository layout, the projects, the packages.

## How to maintain it

**A landing change adds its entry to the page for the artifact it changes, in the same commit**, with a `Look for` cell naming the literal strings an application would contain if the change affects it — or the `nothing literal - <how to tell instead>` form where it has none. Mark an entry **planned** while it is only decided and **done** once the code has changed. Keep it generic: no customer names, paths or schema. [tools/docs-migration-notes/README.md](../tools/docs-migration-notes/README.md) has the rules in full and `python tools/docs-migration-notes/check_notes.py` checks them. **An entry taking the `nothing literal` form on a page that the *What will have changed under you* chapter of [migrating-to-4.0.md](migrating-to-4.0.md) does not already name needs that chapter's list of pages extended in the same commit**: the guide links pages rather than entries, so that list is the one place a new entry can leave it short.

Each page is capped at 4,000 words, checked by `python tools/docs-size-check/check_size.py`. A page that outgrows the cap is split into a parent page beside a folder of its own name, as `d4-language.md` already is; the cap is not raised.

NOTE: accepted tradeoff — twenty-eight citations of `docs/migration-notes.md` in seventeen files under `src/` and `tests/` (C# comments, three shipped D4 coverage scripts and one project file) name no page or section, and they land on this index on purpose: they are pointers to the record, not links into it. Repointing each at a page would be a large diff through engine source for no reader's benefit. Revisit if a reader reports being unable to find the entry such a citation meant.
