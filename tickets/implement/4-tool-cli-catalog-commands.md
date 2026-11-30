description: Add commands to the new command-line program for rebuilding an application's database definitions on a fresh instance, writing those definitions out as a script, and checking that every definition a running instance holds can still be read.
prereq: tool-cli-skeleton
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/CommandLine.cs, src/hosts/Cli/CatalogCommands.cs (new), tests/DAE.Server.Tests/CliCatalogCommandTest.cs (new), docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md
difficulty: medium
----
# `dataphor catalog` — rebuild, export, verify

The third WS10 work item. These three verbs are what makes the product's chosen upgrade path scriptable. 4.0 does not migrate a 3.x catalog: a deployment rebuilds its catalog from scripts as routine maintenance (plan decision, *No migration*), and the plan says what the product owes that workflow is that a rebuild is **fast and scriptable from the command line**. That is this ticket.

```
dataphor catalog rebuild  [connection options] --script <file>… [--register <Library>…] [--fresh] [--yes] [--stop-on-error]
dataphor catalog export   [connection options] [--library <Name>] [--server-state] [--output-file <path>]
dataphor catalog verify   [connection options] [--output text|json]
```

Every verb takes the shared connection options `tool-cli-skeleton` defined, so each can run against a running instance or against an engine started inside the tool.

## `export`

Three D4 operators already do the whole job and are declared in `src/engine/DAE/Schema/SystemCatalog.d4`:

- `ScriptCatalog()` — the whole catalog as D4. The default.
- `ScriptLibrary(<Name>)` — one library's objects. `--library`.
- `ScriptServerState()` — the server's own state. `--server-state`.

So `export` evaluates one expression and writes the string it returns to `--output-file` or to standard output. Exactly one of the three selections; two given is a usage error. Write the file with the encoding and line endings `D4TextEmitter` produces (it writes carriage-return/line-feed pairs) — the output is a D4 script a person will read in Dataphoria and feed back to `catalog rebuild`, so it must round-trip. There is already a test fixture in the suite that asserts a generated page's line endings against the emitter's, which is where to look for how that was handled before.

`--output` has no meaning here (the result is one D4 script, not a table), so this verb does not take it. Say so rather than accepting and ignoring it.

## `verify`

"Check that every stored object loads". The catalog is loaded **lazily** from the catalog store, so starting a server proves almost nothing about the objects in it: an object with a broken definition, a missing class name or a dropped dependency is only discovered when something asks for it, which in a deployment means when a user opens a form.

Make the tool ask for all of them. For each row of the `Objects` system table, in object-identifier order, evaluate `System.Script(<name>)` in its own batch and discard the result: scripting an object forces it loaded and emitted, so an object that cannot be loaded raises there. Collect every failure rather than stopping at the first, and report a count plus each failure's object name, library and error text. Exit 0 when every object loaded, 1 when any did not.

`ScriptCatalog()` would also force everything loaded in one call, and it is the first thing to reach for. It is the wrong shape for this verb: it fails on the **first** bad object and tells an operator one name, where a verify pass is run precisely to get the list. Record that choice at the site.

The object set to walk and how to name it are decisions for the implementer to settle by looking at the `Objects` and `CatalogObjects` system tables and at what `Script` accepts — a name that needs qualifying, an object whose kind `Script` does not emit, and a system object the caller has no right to read are all real cases, enumerated below.

## `rebuild`

Create or empty an instance's catalog, register the libraries an application needs, and run the application's own scripts against it in the order given.

`store-rebuild-workflow` is the reference for the sequence, and its test `StoreRebuildWorkflowTest.RebuildRegistersLibrariesAndSurvivesRestart` is what this verb automates: on a fresh instance, register the requisite libraries, then create the roles, rights, users, device users, tables and views the application's scripts define, then restart and find everything there. Measured 1.4 seconds for the sample set, so "fast" is already true and this verb does not have to make it so.

Steps, in order:

1. Resolve the connection, which for a rebuild is nearly always `--in-process` with a library directory and an instance directory of the deployment's own, or a named instance of the machine's list.
2. With `--fresh`: delete the instance's existing catalog store before starting. **This destroys data.** Require `--yes` on a non-interactive run and prompt otherwise; print the exact path that will be deleted before doing it. Without `--fresh`, run against the catalog as it is — which is what an operator wants when re-running one script.
3. `--register <Library>`, repeatable, in the order given: evaluate `RegisterLibrary(<Name>)` for each. The engine registers a library's requisites for it, so naming the application's top library is normally enough.
4. Each `--script <file>`, in the order given, run as one D4 script through the same path `d4 run` uses.
5. Report per step: what was registered, each script with its elapsed time and its error if it failed, and a final line. `--stop-on-error` stops at the first failing script; the default runs them all and exits 1 if any failed, because a rebuild script set is usually independent enough that an operator wants the whole list of failures.

## Edge cases & interactions

- **`--fresh` against a catalog store that is not a file.** The SQLite store keeps the catalog in a file in the instance directory and deleting it is meaningful; the SQL Server and PostgreSQL stores keep it in a database on a server, where "delete the catalog" means dropping tables on someone else's server. Refuse `--fresh` for a non-SQLite store with a message saying so and naming what the operator should do instead. *Test*: `--fresh` against an instance configured on the SQL Server store exits 2 with that message, and needs no database server to show it.
- **`--fresh` while a server is running on that instance.** The file is held open and the delete fails. Report it as "the instance is running; stop it first" with the path, not as a file-permission error. *Test* with an in-process engine started by the test and then a `--fresh` attempt against the same directory.
- **`--fresh` and the sidecar files.** `store-rebuild-workflow` asserts that a stopped SQLite catalog directory holds only the catalog file, with no write-ahead-log or journal sidecar. A `--fresh` that deletes the catalog file and leaves a sidecar behind would start a server on a half-deleted catalog. Delete the whole set, and assert the directory is empty of them afterwards. *Test*.
- **A script file that does not exist, is unreadable, or is empty.** An empty script is a success with no batches; a missing file is an error that stops the run before anything is registered, because a rebuild that silently skips a step is the failure mode this verb exists to prevent. *Test*.
- **`--register` of a library that is not in the library directories.** The engine raises; report which name and which directories were searched. *Test*.
- **`--register` of a library that is already registered.** `RegisterLibrary` is not idempotent in general; an operator re-running a rebuild hits this. Check the `Libraries`/`LoadedLibraries` system tables first and report "already registered" as a step that did nothing, rather than letting the error through. *Test*.
- **`verify` and an object whose name needs qualifying**, and an object kind `Script` does not emit. The `Objects` table carries every catalog object, including ones that are not independently scriptable (a column, a key, a reference, an object inside an operator). Walking all of them would report failures that are not failures. Settle which rows to walk by measurement against a bare catalog, record the rule at the site, and *test* it: a `verify` of a bare in-process engine must report zero failures. That case is the one that keeps the rule honest, because a bare catalog is the engine's own System set and every object in it is correct by construction.
- **`verify` as a user who may not read everything.** The engine's rights checks apply, so a non-administrator's verify reports failures that are permission errors, not broken objects. Distinguish them in the report, or say in `--help` that verify is meant to be run as an administrator. *By inspection*.
- **`verify` on a large catalog.** One prepare-and-evaluate per object; a deployed application's catalog has thousands. Report progress, and do not hold every emitted script in memory — the result of each `Script` call is discarded, so nothing needs keeping but the failures. *By inspection*; leave a tripwire if the walk turns out to be slow: `// NOTE: one prepare per object; if verify becomes slow on a real catalog, a single ScriptCatalog() pass is the fast path that gives one failure instead of a list.`
- **`export` of a library that is not registered.** `ScriptLibrary` raises; report the name. *Test*.
- **`export` to a path whose directory does not exist**, and to a file that exists. Create the directory, overwrite the file, and say which in the output. Do not prompt — this verb is for scripts. *By inspection*.
- **An in-process engine writes into its library directory**, and a rebuild run against the runtime layout's own `Libraries/` would rewrite the build's output. The user guide must say to point `--library-directory` at a copy; the tests must do it. *By inspection*.
- **Interaction with `bug-client-catalog-rebuild-reuses-object-ids`** (complete): a rebuild on a fresh catalog restarts object identifiers, which a client holding a cached catalog across the rebuild would read wrongly. A `rebuild` run is therefore something clients must reconnect after. Say so in the user guide; no code here.
- **Interaction with `security-password-storage-design`** (WS11, backlog): rebuild scripts create users and device users with passwords, some in the existing encrypted form, which that ticket records as a compatibility surface. This verb only runs the scripts, so it inherits whatever that design settles. No code here, one sentence in the user guide.

## Tests

One fixture, `tests/DAE.Server.Tests/CliCatalogCommandTest.cs`, every case against an in-process engine in a directory of its own (`TestEnvironment.NewDirectory`, `TestInstanceLayout`), so no case needs a port, a service or machine state.

The cases that earn their place are the ones above marked *Test* — each is a boundary or a branch, not wiring. The two that matter most:

- `verify` of a bare in-process engine reports zero failures. This is the case that pins the object-set rule; without it, a rule that walks too much or too little looks the same as a correct one.
- `rebuild --fresh` deletes the catalog and its sidecars, registers a library and runs two scripts, and a restart afterwards finds what the scripts created. This is the end-to-end claim the verb makes, at the smallest layer that shows it.

Run, and name in the handoff: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliCatalogCommand|FullyQualifiedName~CliD4Command|FullyQualifiedName~StoreRebuildWorkflow"`.

## TODO

- `CatalogCommands.cs`: the three verbs over the shared connection options.
- `export`: the three operator selections, mutually exclusive, written with the emitter's line endings.
- `verify`: settle the object-set rule by measurement against a bare catalog, record it at the site, walk and collect, and report in both output formats.
- `rebuild`: the five steps, `--fresh` with its confirmation and its store-kind refusal, `--register`, the ordered scripts, `--stop-on-error`, and the per-step report.
- Register the `catalog` group in `CommandLine.cs`.
- Write `CliCatalogCommandTest` with the cases marked *Test* above.
- Extend `docs/users-guide/command-line-tools.md` with the three verbs, a worked rebuild example, the warning that `--fresh` destroys the catalog, the instruction to point a rebuild at a copy of the library folders, and the sentence that clients must reconnect after a rebuild.
- Extend `docs/architecture/command-line-tools.md` with why `verify` walks objects rather than calling `ScriptCatalog()`; check the page with `python tools/docs-size-check/check_size.py`.
- Mark the `tool-cli-catalog-commands` row of the WS10 table in `docs/modernization-plan.md` **Done**, recording the object-set rule `verify` settled on and what a rebuild of the sample set measured.
