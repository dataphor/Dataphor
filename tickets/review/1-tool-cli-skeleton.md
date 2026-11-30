description: Review the new command-line program for Dataphor and its two first commands: run a D4 script, and evaluate a D4 expression, either against a server that is already running or against an engine the program starts inside itself.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/Dataphor.Cli.csproj, src/hosts/Cli/Program.cs, src/hosts/Cli/CommandLine.cs, src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/D4Commands.cs, src/hosts/Cli/ScriptResultWriter.cs, src/hosts/Cli/Properties/AssemblyInfo.cs, Directory.Packages.props, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, tests/DAE.Server.Tests/CliCommandLineTest.cs, tests/DAE.Server.Tests/CliD4CommandTest.cs, tests/DAE.Server.Tests/HostProgramTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, docs/architecture/command-line-tools.md, docs/architecture.md, docs/users-guide/command-line-tools.md, docs/users-guide/README.md, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
# Review: the `dataphor` command-line program and its `d4` commands

The first WS10 work item. It adds the program every later WS10 ticket hangs commands on, and the two commands an operator needs first.

## What was built

**A new project**, `src/hosts/Cli/Dataphor.Cli.csproj`: plain `net10.0` `Exe`, assembly and executable `dataphor`, root namespace `Alphora.Dataphor.Cli`, six source files. It references `Base`, `DAE`, `Server`, `DAE.Client` and all three catalog store projects (the last three for the reason `DAEServer.csproj` records: `--in-process` starts a server in this process, and on .NET 10 a store assembly the executable's dependency file does not name cannot be loaded by simple name), plus `CoreWCF.NetTcp` and the ASP.NET Core framework reference so that no `NU1902` is reported. Both configurations build with **0 errors and 0 warnings**.

**The parser** is the `System.CommandLine` package, version 3.0.0, added to `Directory.Packages.props` with the measured facts in its comment. Nothing about `D4Runner.exe`'s vendored parser changed; `tool-d4runner-shim` owns that.

**The command surface**:

```
dataphor d4 run  [<file>]  [--script <text>] [--output text|json] [connection options]
dataphor d4 eval  <expression>               [--output text|json] [connection options]
```

Connection options, one shared set built once per command and meant to be reused by every later WS10 command: `--alias`, `--host`, `--instance`, `--port`, `--user`, `--password`, `--encrypted-password`, `--in-process`, `--library-directory` (repeatable), `--instance-directory`.

**Two connection shapes behind one seam** (`ConnectedSession`, which carries a session and the teardown that goes with it): a `DataSession` over a `ConnectionAlias` or a saved alias name, and an engine constructed, started and stopped in this process. The in-process configuration is built in `ConnectionOptions.InProcessConfiguration` rather than taken through `InProcessAlias`/`ServerConnection`, and the reason is recorded at the site.

**Exit codes** 0 / 1 / 2 (ran and succeeded / ran and failed / command line not understood), with every refusal expressed as a *parse* error so that it lands on 2.

**Five wiring points** done: `Dataphor.slnx` (`/hosts/`), the Bin list of `tools/layout/Layout.csproj`, the `reported` list of `tools/coverage-report/areas.json`, both program lists of `HostProgramTest`, and the three `AGENTS.md` places.

**Documentation**: a new architecture page `docs/architecture/command-line-tools.md` with the pointer from `docs/architecture.md`; a new user guide page `docs/users-guide/command-line-tools.md` linked from `docs/users-guide/README.md`; one entry under *Platform and deployment* in `docs/migration-notes.md`; the WS10 row marked **Done** in the plan.

## Decisions a reviewer should weigh

**`d4 eval` supplies the `select`.** A batch is an expression to the engine only when it is a select statement (`ServerBatch.IsExpression` is `_batch is SelectStatement`), so a bare `1 + 1` is a *statement* whose value is discarded: measured, `dataphor d4 eval "1 + 1"` printed nothing and warned "Possibly incorrect use of expression as a statement" before this was handled. `eval` therefore runs `select <expression>`, and leaves a leading `select` the caller wrote alone rather than doubling it into a syntax error. That tolerance is the one piece of guessing in the implementation; it is three lines in `D4Commands.AsExpressionBatch` with the reasoning above it, and `ARemoteEvalWritesTheValueAndNothingElse` covers the supplied form.

**The text and JSON formats sit behind one interface but execute the script differently.** The text writer calls `ScriptExecutionUtility.ExecuteScript`, so the padded-column output is byte-identical to what Dataphoria and `D4Runner` produce by construction. The JSON writer walks the batches itself, because that code hands out formatted text and not columns and rows. It copies `ExecuteScript`'s control flow deliberately - the same prepare, the same give-up-after-a-compiler-error rule, one catch around the whole script - so the two formats stop a script at the same point. **This is the duplication most worth a reviewer's eye**: if `ScriptExecutionUtility` ever changes that flow, the JSON writer will not follow it.

**The positional validator is the whole fix for a silently-executed typo, and `--` is not an escape from it.** Measured 2026-11-30: with a free positional, `System.CommandLine` binds `--nope` to it and runs the command, so `dataphor d4 run --quiett` would have been compiled as D4 and exited 0. A validator on each positional rejects a value beginning with `-` or `/`. The `--` escape the ticket expected to work does **not**: the `DoubleDash` token is visible only on `ParseResult.Tokens`, never from an argument's own result, so a value after `--` reaches the validator looking exactly like one before it (measured, and pinned by a test case so a later library version changing it is noticed). The cost is that a script file whose name really begins with `-` or `/` cannot be named positionally; the `NOTE:` at the site says the escape to add is a `--file` option if that ever comes up.

**`--in-process` does read the machine's instance list.** The ticket's wording said it "neither reads nor writes the machine's instance list unless `--instance` names an entry of it". It cannot know whether the name is an entry without reading the list, so the help text, the architecture page and the user guide all say the honest thing instead: it reads the list to find `--instance`, never writes it, opens no port and registers nothing, and `DATAPHOR_INSTANCE_DIRECTORY` redirects which list is read.

**A cause that repeats its message is suppressed.** The engine wraps framework exceptions and carries their text outright, so a division by zero arrived as `Attempted to divide by zero.` followed by `caused by: Attempted to divide by zero.`, and as a `cause` in the JSON identical to the `message`. Both are now left out when the text is the same. This is a small judgement call applied in two places (`Failure.Describe`, `JsonScriptResultWriter.NewError`) and is not covered by a test of its own.

## Use cases to exercise

Every one of these was run by hand against the built program in the runtime layout, with `DATAPHOR_INSTANCE_DIRECTORY` and the library and instance directories pointed under a scratch folder.

```
dataphor --help | dataphor d4 --help | dataphor d4 run --help | dataphor --version        exit 0
dataphor                                                                                  exit 2, "Required command was not provided"
dataphor d4 eval "1 + 1" --in-process --instance X --library-directory L --instance-directory I
                                                                                          prints 2
dataphor d4 eval "select 1 + 1" ...                                                       prints 2 (leading select accepted)
dataphor d4 eval "Libraries over { Name }" ...                                            padded table, dashed rule
dataphor d4 eval "Libraries over { Name }" ... --output json                              one JSON object
dataphor d4 eval "nil" ... --output json                                                  "value": null
dataphor d4 eval "{ 1, 2, 3 }" ... --output json                                           columns ["Elements"], three rows
dataphor d4 eval "Libraries over { }" ... --output json                                    "columns": [], rowCount 1
dataphor d4 eval "table { }" ... --output json                                             "columns": [], no rows
dataphor d4 eval "Libraries where false over { Name }" ... --output json                   one column, no rows
dataphor d4 run --script "select Nope;" ... --output json                                 exit 1, error on stderr and in the object
dataphor d4 run --script "1 + 1;" ... --output json                                       exit 0, severity "warning"
dataphor d4 run --script "select 1; select 1 div 0; select 2;" ... --output json           exit 1; batch 1 present with no result, batch 2 absent
dataphor d4 run <file with a UTF-8 byte-order mark> ...                                    runs
dataphor d4 run <file in UTF-16> ...                                                       runs
dataphor d4 run - ... < nul                                                                exit 0
dataphor d4 run <missing file> ...                                                         exit 1, "Could not find file '<full path>'"
```

Refused, all exit 2 with a message naming the problem: `d4 run --nope`, `d4 eval --nope`, `d4 run /File:script.d4`, `d4 run -- --nope`, `d4 run` with no source, a file *and* `--script`, `-` *and* `--script`, `--password` with `--encrypted-password`, `--in-process` with `--host`, with `--port` or with `--alias`, `--library-directory` or `--instance-directory` without `--in-process`, and `--output xml`.

What a reviewer may want to drive that was **not** exercised: a real server over a network rather than loopback; a saved alias by name with `--alias` (deliberately avoided in tests - resolving an alias name creates the machine's and the user's alias folders, known defect K18 - and so exercised only at parse level); an encrypted password produced by a real alias; `--in-process` against an instance that *is* in the machine's list; an in-process run on the SQL Server or PostgreSQL catalog store; and Ctrl+C during a long in-process run.

## Tests added

`tests/DAE.Server.Tests/CliCommandLineTest.cs` - 3 cases, no server and no engine, driving `Program.Run` with the parser's output streams supplied:

| Case | What it verifies |
|---|---|
| `EveryRefusedCombinationExitsWithTheUsageCodeAndSaysWhy` | The 17 refused command lines above each exit 2 **and** carry a diagnosis. Includes the `--` case, which pins measured library behaviour |
| `EveryAcceptedCombinationParsesWithNoError` | The 10 combinations that must be accepted parse clean - each script source on its own, `--alias` beside `--host`/`--port` (the alias wins, it is not an error), both output formats, each password form, repeated `--library-directory` |
| `HelpAndVersionSucceedAndWriteToStandardOutput` | `--help` at root and on a subcommand, and `--version`: exit 0, something on standard output, nothing on standard error |

`tests/DAE.Server.Tests/CliD4CommandTest.cs` - 12 cases. A `HostedInstance` on a reserved loopback port, not listening, serves the remote cases; the two in-process cases each get a library and instance directory of their own under the run folder.

| Case | What it verifies |
|---|---|
| `ARemoteRunExecutesAStatementAndAnExpressionReadsItBack` | The remote branch end to end: a script that creates and populates a table, then an expression that reads it, in the padded-column text format |
| `ARemoteEvalWritesTheValueAndNothingElse` | `eval` prints the value, with no status line and nothing on standard error - which is also what pins the supplied `select` |
| `JsonOutputCarriesTheColumnsAndRowsOfATableResult` | The JSON shape, parsed back with `System.Text.Json`: `succeeded`, one batch, `kind`, `columns`, `rows`, `rowCount`, and a column with no value as JSON `null` |
| `JsonOutputWritesAnEmptyColumnArrayForAResultThatHasNoColumns` | Both of D4's degenerate tables (`Libraries over { }`, `table { }`) produce an empty `columns` array rather than throwing in the result-building code the commands call |
| `JsonOutputWritesAnEmptyRowArrayForAResultThatHasNoRows` | A result with columns and no rows |
| `AScriptThatFailsExitsOneAndPutsTheErrorOnStandardError` | Exit 1, the message on standard error, and the error in the object with its batch index and severity |
| `AScriptThatOnlyWarnsSucceeds` | The one branch in the exit-code decision: warnings alone exit 0, and reach standard error and the object as severity `warning` |
| `AScriptReadFromStandardInputRuns` | The `-` file name |
| `StandardInputThatIsAlreadyAtItsEndIsAnEmptyScript` | An empty standard input neither hangs nor fails |
| `AScriptFileWithAByteOrderMarkRuns` | A UTF-8-with-mark file runs, as it does under `D4Runner` |
| `AnInProcessEvalAnswersWithNoServerRunning` | The in-process branch: an engine built from the command line answers, and wrote its instance folder where it was told to |
| `AnInProcessEngineIsStoppedAfterAScriptThatFails` | The engine is stopped on the error path - proved by deleting the instance folder afterwards, which Windows refuses while the catalog store file is open |

No test for the wiring: the solution, the layout, the coverage report and `HostProgramTest` each already fail without their entry.

## Known gaps, honestly

- **`--alias` is covered at parse level only** (see above). Nothing checks that a saved alias's user and password survive when `--user` is not given, which is a deliberate branch in `ApplyCredentials` and the kind of thing a later ticket's change could break silently.
- **`--encrypted-password` is covered at parse level only.** The code wraps a decryption failure in a message naming the switch; nothing exercises either path. Producing a valid encrypted password in a test means reaching `SecurityUtility`, which would also pin that encoding.
- **An empty script produces one batch, not none.** The ticket expected "a success with no batches"; the parser yields one empty statement batch, so the JSON carries `batches: [{ "index": 0, "kind": "statement", ... }]` and no errors. The test asserts the success and the absence of errors, not the batch count.
- **The JSON writer's duplication of `ScriptExecutionUtility`'s control flow** is the main maintenance risk; see above.
- **Ctrl+C handling is by inspection only.** `ConnectedSession` hooks `Console.CancelKeyPress` and stops the engine best-effort with `Cancel` left false. Nothing tests it, and the comment at the site is explicit that terminating the process releases the store file anyway, so this only makes the stop a clean one.
- **Two `dataphor --in-process` processes against one instance directory** is by inspection: the start failure is wrapped in a message naming the instance, the instance directory and the library directories. The wrapping was exercised only through the success path.
- **JSON string escaping is the `Utf8JsonWriter` default**, so a quote arrives as `"` and non-ASCII as `\uXXXX`. That is valid JSON, ASCII-only and therefore safe through any console code page; the user guide says to read values with a parser rather than by eye. A reviewer who prefers readable output would switch to `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, and should weigh the console-encoding cost.
- **`HostProgramTest`'s layout list still has no `D4Runner.deps.json`**, although `D4Runner` has been in the layout's Bin list for some time and that list's own comment says every Bin program belongs in it. Adding it was outside this ticket, and whether it passes was not measured. Worth a reviewer's judgement: either a one-word addition or a `debt-` ticket.

## Tripwires parked

- `src/hosts/Cli/ScriptResultWriter.cs`, on `JsonScriptResultWriter` - JSON values are D4 display text, not typed; `System.Internet`'s `JSONObjectConveyor` is the mapping to lift out of that library if a caller ever needs typed values. Repeated in the user guide and on the architecture page, because it is a contract an integrator sees.
- `src/hosts/Cli/D4Commands.cs`, on `RejectSwitchShapedValues` - `--` cannot get a value past the positional validator, with the measurement that says why and the `--file` option as the escape to add if a file name beginning with `-` or `/` is ever needed.

## Documentation changed outside the ticket's list

- The plan's **K23** row pointed at `tool-cli-skeleton` as the item that retires `D4Runner.exe`'s vendored parser. This item deliberately did not, so the pointer now names `tool-d4runner-shim`, which is the board ticket that owns it.
- That slug had no row in the plan's WS10 work-item table although the ticket exists on the board, so the row was added (prereq `ui-client-layering`, matching the ticket's own header).

## Commands run

```
dotnet build Dataphor.slnx                                     0 errors, 0 warnings
dotnet build src/hosts/Cli/Dataphor.Cli.csproj                 0 errors, 0 warnings (no NU19xx)
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Cli|FullyQualifiedName~HostProgramTest"
                                                               49 passed, 3 skipped (the MSSQLTextParameterTest
                                                               cases that need DATAPHOR_TEST_MSSQL), 1 m 18 s
python tools/docs-size-check/check_size.py                     17 files, 0 over the limit
python -m unittest discover -s tools/docs-size-check            7 tests, OK
python tools/docs-link-check/check_links.py docs                3834 links, 0 errors
python -m unittest discover -s tools/coverage-report            15 tests, OK
```

The `~Cli` filter also picks up `ClientStackTestFixture` and the `ClientSideCursor` cases, which is why the count is 49 rather than 19. No pre-existing failure was met.
