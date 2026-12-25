# Dataphor

## Summary

Welcome to [Dataphor’s](http://www.dataphor.com) documentation suite.

We’ve divided our documentation into three main categories:

**[User’s Guide](users-guide/README.md)**  
Introduces Dataphor and provides usage guidance.

This Guide provides the following:

- An overview of the motivation behind Dataphor
- A Dataphor platform introduction, covering the anatomy of a Dataphor application and providing tutorials
- A section on using applications built with Dataphor, including Dataphor Server administration

**[Developer’s Guide](developers-guide/README.md)**  
Discusses the declarative approach employed in Dataphor as a solution to many of the technical problems associated with producing software.

It is primarily intended to be read by software engineers; however, much of the material is pertinent for application and database administrators as well.

**[Dataphor Reference](reference/README.md)**  
Dataphor Reference is the material for looking something up: the D4 language’s grammar and the System library that is its vocabulary, the libraries this release ships, the metadata tags, the error-code ranges and the compiler defines, plus overviews of the two .NET layers a program reaches the server through - the Call-level Interface and the Data Access Components. The generated .NET class reference the 3.x documentation carried for those two layers is not here: the tool that produced it is gone, and each page says where to read instead.

## Contents

1.  [Introduction](README.md)

### User’s Guide

1.  [User’s Guide](users-guide/README.md)
    1.  [Product Tour](users-guide/product-tour.md)
        1.  [Architectural Overview](users-guide/architectural-overview.md)
        2.  [Dataphor Server](users-guide/dataphor-server.md)
        3.  [Dataphor Frontend](users-guide/dataphor-frontend.md)
        4.  [Dataphoria Summary](users-guide/dataphoria-summary.md)
        5.  [Frontend Clients](users-guide/frontend-clients.md)
    2.  [Dataphoria](users-guide/dataphoria.md)
        1.  [Aliases](users-guide/aliases.md)
            1.  [Process Defaults](users-guide/process-defaults.md)
            2.  [Client-side Buffering Controls](users-guide/client-side-buffering-controls.md)
        2.  [Dataphor Explorer](users-guide/dataphor-explorer.md)
            1.  [Libraries](users-guide/dataphoria-libraries.md)
            2.  [Applications](users-guide/dataphoria-applications.md)
            3.  [Security](users-guide/dataphoria-security.md)
        3.  [Documents and Designers](users-guide/documents-and-designers.md)
    3.  [Administering Dataphor](users-guide/administration.md)
    4.  [Installing Dataphor](users-guide/installing-dataphor.md)
    5.  [Dataphor Service](users-guide/dataphor-service.md)
    6.  [Deploying the Windows Client](users-guide/deploying-the-windows-client.md)
    7.  [Command-Line Tools](users-guide/command-line-tools.md)
    8.  [Security](users-guide/security.md)
    9.  [Security Posture](users-guide/security-posture.md)
    10. [Troubleshooting](users-guide/troubleshooting.md)
    11. [Using Dataphor Applications](users-guide/using-dataphor-applications.md)
        1.  [Starting a Dataphor Application](users-guide/starting-dataphor-applications.md)
        2.  [Using Dataphor Forms](users-guide/using-dataphor-forms.md)
        3.  [Using Dataphor Controls (UI Components)](users-guide/using-dataphor-controls.md)
    12. [Tutorials](users-guide/tutorials.md)
        1.  [Movie Rental](users-guide/tutorial-movie-rental.md)
        2.  [Book Publishing (with Pubs sample database)](users-guide/tutorial-book-publishing.md)
        3.  [Frontend Components](users-guide/tutorial-sample-components.md)

### Developer’s Guide

1.  [Developer’s Guide](developers-guide/README.md)
    1.  [Introduction](developers-guide/introduction.md)
        1.  [Application Development Considerations](developers-guide/application-development-considerations.md)
        2.  [Database Management Concepts](developers-guide/database-management-concepts.md)
        3.  [Application Development Concepts](developers-guide/application-development-concepts.md)
        4.  [Dataphor Product Anatomy](developers-guide/dataphor-product-anatomy.md)
    2.  [Logical Application Design](developers-guide/logical-application-design.md)
        1.  [Preliminaries](developers-guide/preliminaries.md)
        2.  [Implementing Data Types](developers-guide/implementing-data-types.md)
        3.  [Representing Data with Tables and Views](developers-guide/representing-data.md)
        4.  [Enforcing Business Rules Declaratively](developers-guide/enforcing-business-rules.md)
        5.  [Modeling Process Logic](developers-guide/modeling-process-logic.md)
        6.  [Enforcing Stimulus-Response Rules](developers-guide/enforcing-stimulus-response-rules.md)
        7.  [Enforcing Security](developers-guide/enforcing-security.md)
        8.  [Working With Libraries](developers-guide/working-with-libraries.md)
        9.  [Database Design Techniques](developers-guide/database-design-techniques.md)
    3.  [Presentation Layer](developers-guide/presentation-layer.md)
        1.  [Overview](developers-guide/presentation-overview.md)
        2.  [Putting it all Together](developers-guide/putting-it-all-together.md)
        3.  [Form Automation](developers-guide/form-automation.md)
        4.  [The Space Between the Data](developers-guide/space-between-data.md)
    4.  [Physical Realization](developers-guide/physical-realization.md)
        1.  [Storage Integration Architecture](developers-guide/storage-integration-architecture.md)
        2.  [Devices](developers-guide/devices.md)
        3.  [Scalar Type Mapping](developers-guide/scalar-type-mapping.md)
        4.  [Operator Mapping](developers-guide/operator-mapping.md)
    5.  [D4 Language Guide](developers-guide/d4-language-guide.md)
        1.  [Introduction](developers-guide/d4-introduction.md)
        2.  [Scripts and Execution](developers-guide/d4-scripts-and-execution.md)
        3.  [Lexical Elements](developers-guide/d4-lexical-elements.md)
        4.  [Language Elements](developers-guide/d4-language-elements.md)
        5.  [Catalog Elements](developers-guide/d4-catalog.md)
        6.  [Data Manipulation](developers-guide/d4-data-manipulation.md)
        7.  [Table Operators](developers-guide/d4-table-operators.md)
        8.  [Imperative Statements](developers-guide/d4-imperative-statements.md)
        9.  [Comparison with SQL](developers-guide/d4-comparison-with-sql.md)

### Dataphor Reference

1.  [Dataphor Reference](reference/README.md)
    1.  [D4 Language Grammar](reference/d4-grammar.md)
    2.  [Frontend Components](reference/frontend-nodes/README.md)
    3.  [Call-level Interface (CLI)](reference/call-level-interface.md)
    4.  [Data Access Components (DAC)](reference/data-access-components.md)
    5.  [Error Message Prefix Codes](reference/error-codes.md)
    6.  [Tags](reference/tags.md)
    7.  [System Library](reference/system-library/README.md)
    8.  [Libraries](reference/libraries/README.md)
    9.  [Compiler Defines](reference/compiler-defines.md)

### Misc

1.  [Glossary](glossary.md)
2.  [Bibliography](bibliography.md)
3.  [Writing Documentation](contributing/writing-docs.md)

## Project documents

- [Architecture](architecture.md): how the parts of Dataphor fit together, what talks to what, and where things live on disk. One page per subsystem, under `architecture/`:
  - [Assemblies and projects](architecture/assemblies.md): which assembly holds what, and which project builds it.
  - [Sessions, processes, plans](architecture/sessions-processes-plans.md): how a connection becomes a session, a process, a plan and a cursor.
  - [How an error is reported](architecture/how-an-error-is-reported.md): where an error's position comes from, what source text it carries, everything that shows the two, and which error is reported when the cleanup after a failure fails too.
    - [The source text an error carries](architecture/how-an-error-is-reported/the-source-text.md): what source text a compile or run-time error carries, how much of it, and where each kind of error has it filled in.
    - [When the cleanup fails too](architecture/how-an-error-is-reported/when-cleanup-fails-too.md): when work and the cleanup after it both fail, the work's error is reported with the cleanup's attached; the helpers every such site uses, and where the attachment is shown.
  - [Value lifetime](architecture/value-lifetime.md): which values the garbage collector will not reclaim, who owns each one while it sits in a stack slot, a row or a list, and what releases it.
  - [Operand ownership](architecture/operand-ownership.md): who owns the value handed to a call's operand, which turns on the operand's modifier and on the node that produced the argument.
    - [How a node says it is lending](architecture/operand-ownership/lending-a-value.md): how a plan node is asked to hand over the value it already holds rather than a copy, and which nodes can answer yes.
  - [Catalog and the catalog store](architecture/catalog-and-store.md): the schema objects the server keeps, and the SQL database it persists them in.
  - [Libraries and class loading](architecture/libraries-and-class-loading.md): what a library is, and how a D4 class name reaches a .NET type.
  - [Devices](architecture/devices.md): what translates a query into a back end's own language.
    - [Whose answer a device gives](architecture/devices/whose-answer-a-device-gives.md): which rules decide a comparison, an order or a range evaluated in a database, and what the engine may assume about rows a device has ordered.
    - [The key an adopted table gets](architecture/devices/the-key-an-adopted-table-gets.md): which unique indexes of a table a device did not create become D4 keys, which do not, and which tables it refuses for want of one.
    - [The memory device](architecture/devices/the-memory-device.md): how a table in memory is stored, which orders it can be read in, and what a plan may claim about the sequence a scan gives.
      - [Altering a table on the memory device](architecture/devices/the-memory-device/altering-a-table.md): what an `alter table` does to the trees a table keeps, and how a rolled-back one is brought back into step.
      - [Dropping a table on the memory device](architecture/devices/the-memory-device/dropping-a-table.md): what a `drop table` in a transaction keeps, and how a rolled-back one gives the table back with its rows.
    - [Transactions inside transactions on a SQL device](architecture/devices/nested-transactions.md): how a D4 transaction inside another one reaches the database as a savepoint, and what a statement the database refuses costs.
    - [The PostgreSQL device](architecture/devices/postgresql-device.md): what is proved about that one device, what is not, and how it represents a D4 value.
    - [SQL Server shape columns](architecture/devices/sql-server-shape-columns.md): how the SQL Server device carries a `geography` or `geometry` value as SQL Server's own bytes, and why it maps no comparison for one.
  - [Frontend: from schema to screen](architecture/frontend.md): how a form is derived from the catalog and built on the client.
    - [How big an element on a form is](architecture/frontend/layout.md): what an element asks for, what the container gives it, and what its control spends on its own frame.
  - [High-resolution displays](architecture/high-resolution.md): how the Windows client sizes itself for the screen's real resolution, and what a size written as a fixed number of dots means.
  - [High-resolution displays in the development environment](architecture/high-resolution-dataphoria.md): the same question for the IDE, which answers it by a different convention.
    - [The query plan diagram](architecture/high-resolution-dataphoria/plan-diagram.md): the one surface that computes its own coordinates, and the rule it follows.
  - [Hosting, protocol, discovery](architecture/hosting-protocol-discovery.md): what loads an instance and what it serves, on which addresses.
  - [Transport security](architecture/transport-security.md): what encrypts a connection when an instance is configured for it, where the certificate comes from, and what refuses to serve without one.
  - [Command-line tools](architecture/command-line-tools.md): the programs a deployment runs from a prompt - the four 3.1 executables, kept with their names and switches, and `dataphor`, the one tool new commands are added to - and the exit codes a script reads.
    - [How a dataphor command reaches a server](architecture/command-line-tools/connecting.md): the two shapes a command gets a session in, and where the configuration of the engine it starts itself comes from.
    - [The command groups of the dataphor tool](architecture/command-line-tools/command-groups.md): what each group of commands is for, one page per group.
      - [`dataphor d4`](architecture/command-line-tools/command-groups/d4-group.md): run a D4 script, evaluate one expression, or type D4 at an interactive prompt, in either output format.
      - [`dataphor server`](architecture/command-line-tools/command-groups/server-group.md): host an instance in a console session, and register, remove, start and stop the Windows service for one.
      - [`dataphor catalog`](architecture/command-line-tools/command-groups/catalog-group.md): rebuild a catalog from an application's own scripts, write parts of one out as D4, and check that every object it holds still loads.
      - [`dataphor library`](architecture/command-line-tools/command-groups/library-group.md): list what an instance has and what is on disk, register a library, check a library folder before a server is given it, and run a library's own D4 documents.
  - [On disk](architecture/on-disk.md): where a deployment's files live.
  - [What is alive](architecture/what-is-alive.md): which projects are in use, which are parked, and what the port removed.
  - [Third-party code in the tree](architecture/third-party-code.md): the third-party libraries and binaries the tree carries.
    - [The guard on third-party resources](architecture/third-party-code/resource-guard.md): the test that reads every resource of every assembly this product ships and did not build.
    - [The .NET runtime the product installs](architecture/third-party-code/shipped-dotnet-runtime.md): which maintenance release of .NET a built Dataphor carries, and where that is decided.
- [Modernization plan](modernization-plan.md): the plan for moving Dataphor to .NET 10, with its workstreams, decisions and sequencing. Three records that used to be sections of it are pages beside it now, under `modernization-plan/`:
  - [Known defects](modernization-plan/known-defects.md): the bugs the port has found, cited by number as K1…, each naming the workstream that fixes it.
  - [Appendix A Spike results](modernization-plan/appendix-a-spike-results.md): what the baseline survey's spike measured — the source patches, the compile result per project, the runtime results.
  - [Appendix B Inventory](modernization-plan/appendix-b-inventory.md): what the baseline survey counted — the size of the tree, the compiler constants, the wire contracts, the tests, the checked-in bulk.
- [Migrating an application to Dataphor 4.0](migrating-to-4.0.md): the ordered path for moving an existing application from release 3.1 - stand up an instance, move the libraries and form documents, rebuild the catalog, recompile any custom C# extensions, open the screens - linking the migration notes below at each step rather than restating them.
- [Migration notes](migration-notes.md): the changes that an application, a deployment script or a custom extension will notice. The index; the entries are on one page per kind of thing an application contains, under `migration-notes/`:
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
  - [Extensions: the engine](migration-notes/extensions-engine.md): engine, compiler and runtime types a custom extension builds against.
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
- [Test coverage report](coverage-report.md): what the test suite reaches in the engine and what it does not, measured on one full run with the coverage collector switched on.
- [Performance baseline](perf-baseline.md): how fast the engine is, recorded by the test suite and by the benchmark program so that a large slowdown is visible, and the procedure for the one-off comparison with 3.1.
- [Compiled catalog and precompilation: the research](precompilation-research.md): what a realistic catalog costs to load and what a statement costs to compile, measured, and what that says about compiling catalogs or plans into assemblies.
- [Contributing](contributing/README.md): how to build, test and document the project - what you need installed, which solution to open, where the build puts things, and the conventions the documentation under `docs/` follows.
  - [Running the samples](contributing/running-the-samples.md): how to put a form on screen - start a server out of process, register the sample libraries, and run the Windows client against them.
  - [Node type checklist](contributing/node-type-checklist.md): which user-interface elements have been seen working on .NET 10, which have not, and which no document in the tree can reach.
  - [Release checklist](contributing/release-checklist.md): how a release is made - the version, the checks that have to be green, the three steps that need a person, and the tag that publishes it.
