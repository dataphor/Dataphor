description: The command-line tool can now rebuild an application's database definitions on a fresh instance, write those definitions out as a script, and check that every definition a running instance holds can still be read.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/Program.cs, src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/CommandLine.cs, tests/DAE.Server.Tests/CliCatalogCommandTest.cs, tests/DAE.Server.Tests/CliOutputEncodingTest.cs, docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md, docs/architecture/command-line-tools/command-groups.md, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
----
# `dataphor catalog` — landed

Three verbs, each over operators the engine already ships, with no new project reference:

```
dataphor catalog rebuild  [--fresh [--yes]] [--register <library>...] [--script <file>...] [--stop-on-error] [connection options]
dataphor catalog export   [--library <name> | --server-state] [--output-file <path>]                        [connection options]
dataphor catalog verify                                        [--output text|json]                         [connection options]
```

4.0 does not convert a 3.x catalog: a deployment rebuilds its catalog from its own scripts, and what the product owed that workflow was that the rebuild be scriptable. `rebuild` registers libraries and runs scripts through the same `ScriptExecutionUtility` path `d4 run` uses; `export` evaluates `ScriptCatalog()`, `ScriptLibrary(<name>)` or `ScriptServerState()`; `verify` evaluates `Script` once per catalog object and collects every failure rather than stopping at the first.

The implement stage is commit `ticket(implement): tool-cli-catalog-commands`. Review changed ten files and added one; everything it changed is below.

## Review findings

The implement diff was read before the handoff. The four measurements the handoff said had corrected the ticket were each checked against the code and the schema they rest on, and all four hold. `CatalogObjects.Name` and `Library_Name` are non-nilable `Name` columns, so the walk's casts are safe. The `over { ID, IsSessionObject, IsATObject }` in the object-set expression is load-bearing: without it the natural join would also match on `Name` and `Library_Name`, which the two tables declare with different types. `ServerProcess.Evaluate` unprepares its plan in a `finally` and `CloseCursor` unprepares the cursor's, so the walk leaks no plan over a catalog of any size. And the three stores the product ships are MSSQL, PGSQL and SQLite, so `--fresh`'s file-or-database test is exactly right for the supported set.

What the handoff did not cover was the program's **output encoding**, and that is where the one real defect was. Two silent-success defects were found and fixed, both the same shape as the one the implementer had gone out of their way to close.

### Fixed in this pass

- **The program wrote both output streams in the console's code page, so a redirected export lost characters silently.** Measured on the built program: `catalog export --library General > general.d4` against a catalog carrying an accented title wrote `é` as the single byte `0x82` (code page 850) and destroyed `€` into `?`, where the same export's `--output-file` wrote UTF-8 — so the two routes disagreed on their own bytes and the round trip the user's guide documents did not round-trip. The loss was not the export's: `d4 run` printing a D4 string value and an error message quoting a path went through the same encoding, so this was one class of defect at one site rather than three instances. Fixed at the site that retires the class: `Program.Main` now sets `Console.OutputEncoding` to UTF-8 with no byte-order mark — in `Main` and not in the `Run` the fixtures call, because the code page belongs to the process, and inside a `try` that ignores failure, because the setter reaches a console that a detached process has not got. Verified end to end by hand afterwards: the two export routes are now byte-identical, and a piped export of a catalog with an accented tag was fed back through `catalog rebuild --script` on a second instance with the accent intact. `verify --output json` was unaffected either way, `Utf8JsonWriter` having escaped non-ASCII already.
- **`export --library ""` wrote the library loads and exited 0.** The same silent success as an empty script for an unregistered library, reached by the likelier mistake: a deployment script with `--library "%APP_LIBRARY%"` and that variable unset gets a file that looks like a successful export of its application's library and names none of its objects. An empty `--output-file` fell through the same way, to standard output. Both are now parse-level refusals (exit 2), in the validator that already refuses `--library` beside `--server-state`.
- **Four copies of the start-a-process/`try`/`finally`-stop-a-process dance**, two of them (`EvaluateString`, `EvaluateBoolean`) differing only in `AsString` against `AsBoolean`. Collapsed to one `OnAProcess` and one `Evaluate<T>` that reads the scalar and disposes the value inside the process that produced it; `Execute`, the two typed readers and `verify`'s walk all go through them, so one place decides how long a process lives.
- **The user's guide said "Five things decide what a rebuild does" over six bullets**, and the architecture page had lost the blank line before `## Exit codes and streams`. Both corrected.

### Tests

The implementer's 13 cases were read as code under review. None restates the implementation or verifies a mock, and the two that hold the object-set rule from opposite sides are the pair that makes `verify` worth having; none was cut. Two were added, each for something the review found rather than to raise a count.

- `CliOutputEncodingTest.TheProgramWritesItsOutputAsUtf8WithNoByteOrderMark` — the reproduction of the encoding defect, at the only layer that shows it: the built program as a child process with both streams redirected, reading what it wrote as **bytes**, because a reader over the pipe would decode them with an encoding of the test's own choosing. The command line is the cheapest one that puts text into a stream at all — a `--script` file whose name carries `é€` and does not exist, reported before anything connects — so the case needs no engine and runs in under half a second. Confirmed to fail with the fix backed out and to pass with it in.
- `CliCatalogCommandTest.AScriptThatFailsIsReportedAndOnlyStopOnErrorStopsTheRun` — the rebuild's failure path had no automated coverage at all: not the per-script `FAILED` line, not `--stop-on-error`, and not the `N of M scripts ran, K failed` summary that tells an operator which scripts after the failure ran. That summary is the contract an operator reads when a deployment goes wrong, and the two arms disagree on it by design, which is why one case covers both. Two rows were also added to the refusal table for the empty-selection fix above.

`verify`'s text report — the default format, and the one an operator actually reads — is still exercised by hand only. It was run and is correct (progress every 250 objects, then `Checked 1253 objects in 4727 ms: every one loaded.`), and a case for it would cost another engine start to assert string formatting over data the JSON case already pins. Left out deliberately rather than overlooked.

### Considered and not filed

- **`CatalogCommands.cs` is 1,176 lines**: 823 of code, 247 of comment, 106 blank (measured, excluding nothing). That is about 275 lines of code per verb against `ServerCommands.cs`'s 499 for six thinner verbs, in three self-contained `#region`s over one shared helper region. Not size debt — a split would separate three verbs that share five helpers and one connection seam, for no reader's benefit.
- **A bool option given an explicit value refuses a little too eagerly.** `--server-state false` beside `--library X`, and `--yes false` with no `--fresh`, are refused although the switch is off, because the validators ask whether the switch was *given*. Both refusals exit 2 having done nothing, and the alternative — asking for the value — would let `--fresh false --yes` through. Left as it is.
- **`--fresh`'s store-kind message would misdescribe the SQLCE store** as "a database on a server rather than a file". That store is not supported in 4.0 at all (`ServerCatalogDevice.CheckNotSQLCEStore` raises error 115108 before a server on it starts), so refusing `--fresh` is the right outcome and only the wording would be off, for a configuration the engine itself rejects.
- **`Delete` loses the list of what it removed if a sidecar delete raises after the catalog file has gone.** The report then names the catalog file and carries the framework's own reason, which is enough to act on, and the re-check that follows the delete is what makes a half-deleted catalog a failure rather than a success.
- **`export --library` of a registered library has no case of its own**; the default selection and both failure halves do. Run by hand against a rebuilt catalog, and it is the same `ScriptLibrary` expression as the covered paths.

### Verified

Build: `dotnet build Dataphor.slnx`, 0 errors and 204 warnings on a full rebuild — the same count as at `ticket(implement): tool-cli-catalog-commands`, with none of them in `src/hosts/Cli` or the new fixture.

Tests, the review stage's ring, rerun after every edit and green:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliCatalog|FullyQualifiedName~CliD4|FullyQualifiedName~CliServer|FullyQualifiedName~CliCommandLine|FullyQualifiedName~CliOutputEncoding|FullyQualifiedName~StoreRebuildWorkflow|FullyQualifiedName~HostProgram"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~LibraryLoadingTest|FullyQualifiedName~LibraryAttachTest|FullyQualifiedName~LibraryUpgradeRestartTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~InstanceManagerTest|FullyQualifiedName~ReferenceSignatureGoldenTest"
```

41 cases in 1 m 5 s and 152 in 2 m 37 s. The second ring is the one that matters here: `ReferenceSignatureGoldenTest` is the other reader of `Script` and of `D4TextEmitter`'s line endings, and the library fixtures are the other callers of `RegisterLibrary`. The five-part suite split was not needed — nothing in the diff touches the lexer, parser, compiler, build or coverage machinery. No pre-existing failure was met.

By hand, against `artifacts/layout/debug/bin/dataphor.exe` on a scratch instance with `DATAPHOR_INSTANCE_DIRECTORY` redirected and `--library-directory` pointed at a copy of the layout's libraries: a failing script with and without `--stop-on-error` (exit 1, `3 of 3 scripts ran, 1 failed` and `1 of 2 scripts ran, 1 failed; --stop-on-error stopped the run there`); `verify` in both formats; `export` in all three selections; `--fresh` twice, the second reporting there was nothing to delete; `catalog export --help`, which confirms the refused `--output` is hidden and `--output-file` listed; and the whole export-pipe-rebuild round trip over a catalog carrying `é` and `€`.

Docs: `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py docs` both pass. The architecture pages gained the output-encoding rule (on the parent page, which owns the output formats) and the empty-selection refusal (on `command-groups.md`). The user's guide gained a short *encoding of what the program writes* section, the corrected export paragraph, and the two new exit-code-2 entries. `docs/migration-notes.md` records the UTF-8 change on the program's streams, which a deployment script could notice. `AGENTS.md` names the fifth fixture and the encoding rule, and the plan's WS10 row records the defect, the fix and its reproduction.

## Tripwires carried forward

The implementer's three `NOTE:`s are unchanged and still accurate: `ScriptCatalog()` as the fast path if one prepare per object ever makes `verify` slow, the reason `verify` walks the objects rather than calling it, and the duplicated instance-directory resolution at `InstanceDirectoryOf`. No new tripwire was recorded — both findings worth keeping were fixable, and both are fixed.

## What is still not verified

Unchanged from the handoff, and all of it deliberate: the `--fresh` confirmation prompt itself needs a console no agent here has (the redirected-input refusal is the half that runs, and the fixture always passes `--yes`); `--fresh` against a PostgreSQL-store instance is the same branch as the tested SQL Server case; an unreadable rather than absent script file is the same `catch`; `verify`'s per-object permission failures need rights plumbing no fixture has; and no automated case reaches these verbs over a socket, the connection being `ConnectionOptions`' and covered by `CliD4CommandTest`.

One more is added by the fix: the encoding was verified for a redirected stream and not for an interactive console, where the setting changes the console's code page to 65001. A console still configured for a legacy raster font may show a box where a non-ASCII character should be — strictly better than destroying the character, and the user's guide says what it is and how to check.
