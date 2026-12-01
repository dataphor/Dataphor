description: Review the three new command-line commands for rebuilding an application's database definitions on a fresh instance, writing those definitions out as a script, and checking that every definition a running instance holds can still be read.
prereq: tool-cli-skeleton
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/CommandLine.cs, src/hosts/Cli/Dataphor.Cli.csproj, tests/DAE.Server.Tests/CliCatalogCommandTest.cs, docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md, docs/architecture/command-line-tools/command-groups.md, docs/architecture/command-line-tools/connecting.md, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
# `dataphor catalog` — rebuild, export, verify

WS10's third work item landed: `src/hosts/Cli/CatalogCommands.cs` (1,163 lines) carries `rebuild`, `export` and `verify` over the shared `ConnectionOptions`, registered in `CommandLine.NewRootCommand` beside the `d4` and `server` groups. No new project reference and no new mechanism: each verb drives operators the engine already ships, and each rebuild script goes through the same `ScriptExecutionUtility` path `dataphor d4 run` uses.

```
dataphor catalog rebuild  [--fresh [--yes]] [--register <library>…] [--script <file>…] [--stop-on-error] [connection options]
dataphor catalog export   [--library <name> | --server-state] [--output-file <path>]                      [connection options]
dataphor catalog verify                                        [--output text|json]                       [connection options]
```

## Four measurements contradicted the ticket, and each one changed the work

**Read these first.** The ticket's prose was written from the operator declarations rather than from their behaviour, and four of its premises turned out to be wrong. Each correction is recorded at its code site and in the architecture page; a reviewer who assumes the ticket's version will read the code as wrong.

- **`ScriptLibrary` of a library the server has not registered does not raise.** It emits the objects of the named library, and a library that is not loaded has none, so it answers with an **empty string** and `export --library NoSuchThing` would have written an empty file and exited 0. `export` now asks whether the library is registered before it evaluates anything, and distinguishes *available but not registered* from *no library of that name*. `ExportOfALibraryThatIsNotRegisteredIsAFailureAndNotAnEmptyScript` covers both halves.
- **`ScriptCatalog()` is not the whole catalog**, although the 3.x reference page for it says it "returns a D4 script that would create the entire catalog". Measured on a populated catalog, it emits one `LoadLibrary(...)` statement per registered library and then the System library's own non-system objects, of which a catalog has none — so a rebuilt catalog's application objects (in `General` by default) are in it nowhere. That is coherent rather than broken: registering a library runs its own `Register.d4`, which creates its objects, so restating them would create everything twice. **The default selection was left as the ticket named it** and the help text, the user's guide and the migration note now describe each selection by what it emits, with the recipe for a complete picture (the no-selection export, plus one `--library` per registered library, plus `--server-state`). The reference pages are untouched, being the published 3.x record. *This is the one design call in the ticket worth a second opinion* — see **Decisions a reviewer may want to revisit** below.
- **`RegisterLibrary` leaves the session's current library set to the library it registered.** `LibraryUtility.RegisterLibrary` sets it so the library's own `Register.d4` creates its objects there and puts it back only on the failure path. With one session for the whole run that made the verb non-reproducible: `--register MyApp --script tables.d4` created the tables in `MyApp` where the same `--script tables.d4` alone created them in `General`. `rebuild` now puts the current library back after the registrations and prints one line saying so. The engine is unchanged — that behaviour is what the development environment gives an operator, and changing it would be a compatibility question.
- **`verify` as a non-administrator is better than the ticket feared.** It does not produce a list of spurious per-object failures: the walk's own query over the system tables is refused outright with *User "Plain" does not have access to right "System.CatalogObjectsSelect"*, so an account that may not read the catalog gets one clear error and exit 1. An account that can read the catalog but not every object in it would still report those as failures, so `--help` and the guide still say to run it as an administrator.

## The object-set rule `verify` settled on

The ticket left this to measurement, and it is the rule the whole verb rests on. Recorded in full on `CatalogCommands.ObjectsToVerifyExpression`.

**The `CatalogObjects` rows, minus those whose `Objects` row is a session or application-transaction object, in object-identifier order.** Measured against a bare in-process engine: `Objects` holds 1,704 rows and `CatalogObjects` 1,251 of them. The 453 difference is the objects that belong to another object — 238 table-variable columns, 79 properties, 70 keys, 52 representations, 3 orders, and the defaults, constraints and handlers — whose `Name` is the bare name of a part; `Script('ID')` raises *Unknown identifier "ID"*, so a walk of `Objects` would report 453 failures that are not failures. `Script(Name)` succeeds on all 1,251 `CatalogObjects` rows of a bare catalog. Session objects are excluded because a `create session table` adds a row to `CatalogObjects` (1,252) under a generated `Object_<guid>` name that resolves only from the session that made it.

What is asked of each object is `Length(Script('<name>'))` rather than `Script('<name>')`: the emitting still happens on the server, which is the point, but what crosses the wire is an integer, so a verify of a deployed catalog over a network does not carry thousands of scripts back to be dropped.

## What to test, validate and use

**Build and the targeted tests** (what this stage ran; the review stage's wider ring is below):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliCatalogCommand|FullyQualifiedName~CliD4Command|FullyQualifiedName~StoreRebuildWorkflow|FullyQualifiedName~CliCommandLine|FullyQualifiedName~CliServerCommand|FullyQualifiedName~HostProgramTest"
```

39 cases, all passing, about 58 s. The solution builds with 0 errors; `Dataphor.Cli.csproj` itself reports 0 warnings on a rebuild (the 107 the pass prints are the pre-existing ones from its dependency projects).

**For the review stage, one ring wider.** These commands reach the engine's catalog device and the catalog store, so add `Catalog*`, the store fixtures and the library fixtures:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliCatalog|FullyQualifiedName~CliD4|FullyQualifiedName~CliServer|FullyQualifiedName~CliCommandLine|FullyQualifiedName~StoreRebuildWorkflow|FullyQualifiedName~HostProgram"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~LibraryLoadingTest|FullyQualifiedName~LibraryAttachTest|FullyQualifiedName~LibraryUpgradeRestartTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~InstanceManagerTest|FullyQualifiedName~ReferenceSignatureGoldenTest"
```

The second command is the one that matters most: `ReferenceSignatureGoldenTest` is the other reader of `Script` and of `D4TextEmitter`'s line endings, and the library fixtures are the other callers of `RegisterLibrary`. Nothing in the diff touches the lexer, parser, compiler, build or coverage machinery, so the five-part suite split is not needed.

**By hand, against the built program** (`artifacts/layout/debug/bin/dataphor.exe`). Point `DATAPHOR_INSTANCE_DIRECTORY` at a temporary folder and `--library-directory` at a **copy** of the layout's `Libraries`, never at the layout itself.

```
dataphor catalog rebuild --fresh --yes --in-process --instance Scratch \
  --library-directory D:\Scratch\Libraries --instance-directory D:\Scratch\Instance \
  --register Sample.DetailAdd --script D:\Scratch\schema.d4
dataphor catalog verify  --in-process --instance Scratch --library-directory … --instance-directory …
dataphor catalog export  --library General --in-process --instance Scratch --library-directory … --instance-directory …
```

The use cases worth exercising, and what each one should show:

- **A rebuild on a fresh instance, then a restart.** The step report names each registration with its elapsed time, each script with its elapsed time, the current-library line, and a final count. A second run with no `--fresh` reports the library as *already registered; nothing was done*.
- **`--fresh` twice.** The first run says there was nothing to delete; the second says what it deleted, by file name.
- **A failing script, with and without `--stop-on-error`.** Without it every script runs and the final line reads *N of M scripts ran, K failed*; with it the run stops and the line says so.
- **`--fresh` refusals.** Without `--in-process` (exit 2), with `--yes` but no `--fresh` (exit 2), against an instance whose entry names the SQL Server store (exit 2, no database server needed), and against an instance a server is running on (exit 1, *stop it first*).
- **The confirmation.** At a console, `--fresh` without `--yes` prompts and only `yes` goes ahead; with standard input redirected it is refused with exit 2 and the catalog is left alone. **Only the second half was run** — see the gaps below.
- **`export` into a pipeline.** `dataphor catalog export --library General > general.d4`, then `dataphor catalog rebuild --fresh --yes --script general.d4` on a second instance: the file has to round-trip, which is what the UTF-8-with-no-mark and CRLF rules are for.
- **`verify` against a broken catalog.** The fixture makes one by writing nonsense over a row's `ServerData` in the catalog store file; by hand, the same `update DAEObjects set ServerData = …` with any SQLite client does it.

## The cases the fixture holds

`tests/DAE.Server.Tests/CliCatalogCommandTest.cs`, 13 cases, about 40 s, every one against an in-process engine in a directory of its own under the run folder, with the static instance directory redirected for the fixture's run so that nothing reads or writes `%ProgramData%`.

| Case | What it verifies |
|---|---|
| `EveryRefusedCommandLineExitsWithTheUsageCodeAndSaysWhy` | The eight parse-level refusals each exit 2 and say what to do instead: no verb, an unknown verb, a rebuild with nothing to do, `--fresh` without `--in-process`, `--yes` without `--fresh`, `--library` beside `--server-state`, `--output` on `export`, an unknown `verify --output` |
| `VerifyOfABareEngineWalksEveryCatalogObjectAndFindsNoFailure` | The object-set rule from the side that catches a rule walking too much: zero failures, over a count compared with what the same catalog says `CatalogObjects` holds rather than with a number written in the test |
| `VerifyReportsAnObjectWhoseStoredDefinitionCannotBeLoaded` | The same rule from the side that catches a verb that can never fail: one object's `ServerData` is corrupted in the store file, and exactly that one is reported with its name, library, id and the deserialization error |
| `AFreshRebuildRegistersALibraryRunsItsScriptsAndSurvivesARestart` | The end-to-end claim: `--fresh`, `--register Frontend` (whose requisite `SimpleDevice` the engine registers for it), two scripts, and a restart that finds the library, its requisite and both scripts' objects — asked for by **qualified name**, which is what pins the current-library rule |
| `FreshDeletesTheCatalogStoreAndEverySidecarBesideIt` | A `--fresh` over a catalog with hand-written `-wal` and `-shm` files beside it leaves the catalog directory empty, and prints the path before deleting |
| `FreshIsRefusedForAnInstanceWhoseCatalogIsNotAFile` | An instance list entry naming the SQL Server store is refused with exit 2, the store class in the message, and no database server contacted — and the store's connection string is not echoed, because one can carry a password |
| `FreshSaysTheInstanceIsRunningRatherThanReportingAFilePermission` | With an engine of the test's own running on the same instance directory, the failure reads *stop it first* with the path, and the catalog is still there |
| `AScriptFileThatIsNotThereStopsTheRunBeforeAnythingElseHappens` | The ordering rule: exit 1, the file named, standard output empty, and the instance folder still absent — so no engine was started and nothing was registered |
| `AnEmptyScriptFileIsASuccessWithNoBatches` | An empty `--script` file is a success with nothing on standard error |
| `ALibraryThatIsNotInTheLibraryDirectoriesIsReportedWithThoseDirectories` | The engine's *Object "X" not found* names no directory, so the report adds the ones that were searched |
| `ALibraryThatIsAlreadyRegisteredIsAStepThatDidNothing` | Two `--register` of one library: the first registers, the second reports that it did nothing |
| `ExportOfALibraryThatIsNotRegisteredIsAFailureAndNotAnEmptyScript` | Both halves of the first finding above: a library the server has available but has not registered, and a name it has never heard of |
| `ExportWritesTheFileExactlyAsTheEmitterProducedItAndCreatesTheDirectory` | The directory is created, an existing file is reported as replaced, the bytes carry no byte-order mark, every line feed is part of a CRLF pair, the file matches what the same instance writes to standard output, and the default selection emits `LoadLibrary('General');` and no object definitions (the characterization of the second finding) |

## Decisions a reviewer may want to revisit

- **`export`'s default selection.** It writes the library loads and nothing else, which is what `ScriptCatalog()` emits. An `--all-libraries` switch, or a default that composed `ScriptCatalog()` with one `ScriptLibrary` per loaded library, would make the verb do what the ticket's prose and the 3.x reference page promise. Not done, because the composition invents a shape the product does not have and its ordering across libraries is not obviously safe. If a reviewer wants it, it is a ticket rather than a fix.
- **`--fresh` requires `--in-process`.** The ticket did not say so; it follows from `--fresh` deleting a file on this machine, and the refusal tells an operator to stop the server and rerun with `--in-process`. It is a parse-level refusal, so a deployment script that wanted `--fresh` against a stopped remote instance has no way to ask for it.
- **A failed registration always stops the run**, where a failed script stops it only with `--stop-on-error`. The reasoning is at the site: a script set missing a library it needs is not independent of anything, so running the rest gives a list of failures that all say the same thing.
- **Script files are read before `--fresh` deletes anything.** The ticket put `--fresh` at step 2 and the missing-file check at step 4's edge case; the order is reversed here so that a mistyped file name cannot leave an emptied catalog behind.
- **The two run-time refusals exit 2 rather than 1** — the store-kind one and the one for a connection string that names no data source. They are decided after the command line is read, but what is wrong is still the command line.
- **The exported file is verbatim**, which means it keeps the emitter's leading line break and has no trailing newline. That is deliberate (the file is exactly what the server emitted, so an export is comparable with what the development environment produces), but it is a wart a reviewer may dislike.

## Known gaps

- **The `--fresh` confirmation prompt itself was never run** — it needs a console this agent has not got. The refusal where standard input is redirected was run (exit 2, catalog untouched), and the fixture always passes `--yes`. The prompt is five lines in `Confirmed`; a human should type at it once.
- **No test reaches these verbs over a socket.** The fixture is in-process only, deliberately: the connection is `ConnectionOptions`' and `CliD4CommandTest` covers both shapes. All three verbs *were* run by hand against a real `dataphor server run` on a private instance list (port 18761): `verify` 1,251 objects in 4.4 s and 1,325 in 3.7 s after a registration, `rebuild --register Frontend` 739 ms, `export --library Frontend` 23,711 characters of D4. That by-hand run is the only thing that says the one remote-specific risk is handled — a value read back over the wire is disposed where it is read.
- **`--fresh` against a PostgreSQL-store instance is untested**; it is the same branch as the SQL Server case, which is tested.
- **An unreadable (rather than absent) script file is untested.** It is the same `catch` in `ReadScripts`; a `FileShare.None` lock would exercise it, and was left out rather than make a case depend on Windows file-sharing semantics in a `net10.0` test project.
- **`export --server-state` has no case of its own** — exercised by hand only. It is one more expression through the same code path as the other two selections.
- **`verify`'s per-object permission failures are untested.** The all-or-nothing case (an account refused the catalog query) was run by hand; an account that can read the catalog but not every object in it would need rights plumbing a fixture does not have today.
- **No measurement of `verify` on a large catalog.** The biggest catalog measured is 1,333 objects at about 3.4 s. A deployed application's catalog has thousands, and the walk is linear in them; the tripwire below says what to do if that turns out to be slow.

## Tripwires recorded (not tickets)

- `src/hosts/Cli/CatalogCommands.cs`, at `Verify`: `// NOTE: one prepare and evaluate per object; if verify becomes slow on a real catalog, a single ScriptCatalog() pass is the fast path that gives one failure instead of a list.`
- `src/hosts/Cli/CatalogCommands.cs`, at `InstanceDirectoryOf`: a `NOTE:` recording that it repeats `Server.InstanceDirectory`'s own resolution rule, because that property resolves only once the server has left the stopped state and `--fresh` runs before anything starts — so it is the second place to change if the engine's rule ever changes.

## Documentation

- `docs/users-guide/command-line-tools.md`: a *Rebuilding, exporting and checking a catalog* section with the synopsis, a worked rebuild example and its step report, the five things that decide what a rebuild does, the `--fresh`-destroys-the-catalog warning with its three refusals, the two things to do around a rebuild (point at a **copy** of the library folders; clients must reconnect), the sentence about rebuild scripts carrying passwords, what each `export` selection emits, `verify`'s purpose and the run-as-an-administrator note, `verify`'s JSON shape, and the new exit-code rows.
- **The architecture page was at the 1,500-word cap**, so it is now a parent beside a folder, as the hierarchy rule requires: `docs/architecture/command-line-tools.md` (985 words: the programs, the output formats, the exit-code contract), `command-line-tools/command-groups.md` (1,235: the server group, the catalog group, why `verify` walks the objects, and the four findings) and `command-line-tools/connecting.md` (466: the two connection shapes). `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py docs` both pass.
- `docs/migration-notes.md`: one row for the new command group, with the `--fresh` warning, the reconnect rule and the *not a backup* note about the default export.
- `docs/modernization-plan.md`: the WS10 row marked **Done**, with the object-set rule, the rebuild measurements and the four findings.
- `AGENTS.md`: the `src/hosts/Cli` layout row now names the three `catalog` verbs and the fourth fixture.

## Measurements worth keeping

- A rebuild of the sample set, in-process and Debug on the slow machine: registering `Sample.DetailAdd` (requisite closure `Frontend`, `SimpleDevice`) 645 and 833 ms over two runs; two small scripts 7–11 ms each. About 0.7 s of work in a command whose wall clock is about 5 s, the rest being the in-process engine's own start and stop. `StoreRebuildWorkflowTest`, the same sequence with no command line, measures 782–816 ms. So the plan's *fast and scriptable* was already fast; this item made it scriptable.
- `verify`: a bare engine 1,251 objects in 3.2–4.4 s; the rebuilt sample catalog 1,333 objects in 3.2–3.4 s; over a socket 1,325 objects in 3.7 s.
