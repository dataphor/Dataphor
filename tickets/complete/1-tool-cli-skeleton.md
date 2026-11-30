description: A new command-line program for Dataphor, `dataphor`, with its first two commands: run a D4 script, and evaluate a D4 expression, either against a server that is already running or against an engine the program starts inside itself. Built, reviewed and landed.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/Dataphor.Cli.csproj, src/hosts/Cli/Program.cs, src/hosts/Cli/CommandLine.cs, src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/D4Commands.cs, src/hosts/Cli/ScriptResultWriter.cs, src/hosts/Cli/Properties/AssemblyInfo.cs, Directory.Packages.props, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, tests/DAE.Server.Tests/CliCommandLineTest.cs, tests/DAE.Server.Tests/CliD4CommandTest.cs, tests/DAE.Server.Tests/HostProgramTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, docs/architecture/command-line-tools.md, docs/architecture.md, docs/users-guide/command-line-tools.md, docs/users-guide/README.md, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
# Done: the `dataphor` command-line program and its `d4` commands

The first WS10 work item. It adds the program every later WS10 command group hangs commands on, and the two commands an operator needs first.

## What shipped

**A new project**, `src/hosts/Cli/Dataphor.Cli.csproj`: plain `net10.0` `Exe`, assembly and executable `dataphor`, root namespace `Alphora.Dataphor.Cli`, six source files, 0 warnings in both configurations. The parser is the `System.CommandLine` package 3.0.0. Nothing about `D4Runner.exe`'s vendored parser changed; `tool-d4runner-shim` owns that.

**The command surface:**

```
dataphor d4 run  [<file>]  [--script <text>] [--output text|json] [connection options]
dataphor d4 eval  <expression>               [--output text|json] [connection options]
```

One shared set of connection switches, built once per command and meant to be reused by every later WS10 command: `--alias`, `--host`, `--instance`, `--port`, `--user`, `--password`, `--encrypted-password`, `--in-process`, `--library-directory` (repeatable), `--instance-directory`. Two connection shapes behind one seam (`ConnectedSession`): a `DataSession` over a `ConnectionAlias` or a saved alias name, and an engine constructed, started and stopped in this process. Exit codes 0 / 1 / 2 (ran and succeeded / ran and failed / command line not understood), with every refusal expressed as a *parse* error so that it lands on 2.

**Wired in** five places: `Dataphor.slnx`, the Bin list of `tools/layout/Layout.csproj`, the `reported` list of `tools/coverage-report/areas.json`, both program lists of `HostProgramTest`, and the three `AGENTS.md` places. **Documented** in a new architecture page, a new user's guide chapter, one migration-notes entry and the plan's WS10 row.

The implement stage's own account of what it built and why is in `ticket(implement): tool-cli-skeleton`, which also records the decisions it wanted weighed. All of them were weighed below.

## Review findings

Read the implement diff first with fresh eyes, then the handoff. Checked by reading every line of the six new source files and the two new fixtures against the code they call (`ScriptExecutionUtility`, `DataSession`/`Session`, `ServerConnection`, `ServerConfiguration`, `Engine.Start`, the D4 lexer), and by running the build, the targeted tests and the documentation tools. Everything below was resolved in this pass except the one arm handed to `tool-d4runner-shim`.

### Defects found and fixed

- **`d4 eval` dropped the `select` for any expression naming an object whose name begins with `select`.** `AsExpressionBatch` decided the caller had already written the keyword when the character after the six letters was not a letter or a digit — but D4's lexer takes an underscore as an identifier character too (`src/engine/DAE/Language/Lexer.cs:460`), so `Select_Items` read as *the keyword `select` followed by punctuation*. The batch was then a statement whose value is discarded: nothing printed, a warning, and an exit code of 0 saying it worked. Fixed with a named `IsIdentifierCharacter` test that matches the lexer. The reproduction is `CliD4CommandTest.AnExpressionNamingAnObjectWhoseNameBeginsWithSelectIsEvaluated`, and it was **verified to fail without the fix** (the batch's reported kind came back `statement`), not merely to pass with it.
- **`dataphor d4 eval "-1"` was refused as a misspelled switch.** The positional validator rejected every value beginning with `-` or `/`, which catches the typo it was written for and also catches a perfectly good expression starting with a minus sign, with no escape (`--` provably cannot supply one — the implement stage measured that and pinned it). An option's *name* begins with a letter, so the rule is now: `--anything`, or `-`/`/` followed by a letter. `--nope`, `-quiett` and `/File:script.d4` are still refused — the first and third already had cases, and `-quiett` now has one so the new rule is pinned from both sides — and `-1` has an accepted case.
- **`--port 0` was ignored in silence.** Only a positive number reached the alias, so `--port 0` quietly meant "ask the machine's listener", which is what giving no `--port` at all means. That is precisely the class of bug the rest of this command line's validators exist to close, so it is closed the same way: a port outside 1–65535 is a parse error naming the range, with a refused case.

### Documentation corrected

Treated as out of date until read. Four claims did not match the code:

- **The user's guide said an expression with no value "prints as nothing".** In the default text format it prints `<No Value>` (`ScriptExecutionUtility` appends `Strings.Get("NoValue")`); `null` is the JSON format's answer. Both now stated.
- **`--output json` does not always write an object.** A failure *before* the script runs — no connection, an engine that would not start, a script file that is not there — is reported on standard error and leaves standard output empty, because the writer is only reached once a session is open. The guide promised "one JSON object on standard output" unconditionally, which would have an integrator treating empty output as a parse failure. The boundary is now stated in the user's guide and on the architecture page, pointing at the exit code as the contract.
- **A relative `--library-directory` or `--instance-directory` does not mean what a command-line user expects.** The engine resolves the first against the installation's `bin` folder and the second against the machine's instance folder, never against the current directory. Added to the user's guide as the first of the three things to know before using `--in-process`.
- **The size of the parser being replaced was wrong.** `Directory.Packages.props` and the plan's WS10 *Current state* both called it a "500-line parser"; `src/hosts/D4Runner/CommandLineArguments.cs` is **1,461 lines** (`wc -l`) — the figure the `tool-d4runner-shim` ticket already carries correctly. Both corrected, and the plan's line now also says that `DAEServer`'s copy is gone.

Everything else in the four documents checked out against the code, including the `--host`, `--instance` and `--user` defaults (`localhost`, `Dataphor`, `Admin`), the claim that `ServerConfiguration.ApplyTo` carries no network settings, the seven-executable count in `bin\`, and the claim that a saved alias's own user and password survive when `--user` is not given (`Session.AliasName`'s setter clones the alias's `SessionInfo`, and `ApplyCredentials` writes only what was given).

### Source hygiene

One ordering fix: the new `System.CommandLine` entry had been inserted *inside* `System.Data.*` in `Directory.Packages.props`, which is otherwise strictly alphabetical. No size findings — the largest new file is `ScriptResultWriter.cs` at 500 lines (`wc -l`), well inside this repository's band, and the others are 33 to 378. The comments are all of the kind that says something the code cannot; none narrates a statement. Resource cleanup checked on every path: the remote session disposes on a failed open, the in-process engine is stopped on a failed connect and on every path out of `Execute`, and `Engine.Start` already calls `Stop` on its own failure, so the command line's wrapping of a start failure correctly does not stop it twice.

### Tests

The implementer's 15 cases were reviewed as code. **None was cut** — each pins either this program's own branching (the exit-code split, the validators, the result shapes that are boundaries in the code the commands call) or a compatibility characterization this project's testing rule asks for (a byte-order-marked file read the way `D4Runner` reads one). **Three were added**, each for something found or left unverified rather than to raise a count:

| Case | Why it exists |
|---|---|
| `AnExpressionNamingAnObjectWhoseNameBeginsWithSelectIsEvaluated` | The reproduction of the `select`-keyword defect, verified to fail without the fix |
| `BothOutputFormatsStopAFailingScriptAtTheSameBatch` | The one contract the two output formats share and nothing checked. The implementer named the JSON writer's restatement of `ScriptExecutionUtility`'s control flow as the main maintenance risk; a failing middle batch now proves both formats stop in the same place |
| `-quiett`, `--port 0` (refused) and `-1` (accepted) in `CliCommandLineTest` | The two new validator rules, from both sides |

### Found, and handed to the ticket that owns it

**`D4Runner.exe` cannot host an embedded in-process alias on .NET 10.** Met while checking `HostProgramTest`'s two lists, where the handoff flagged that `D4Runner.deps.json` was missing from the layout list although `D4Runner` has been in the layout's Bin list for some time. Measuring that turned up more than a missing entry: `/AliasName:` reaches the client's `DataSession.AliasName`, and an alias marked embedded takes `ServerConnection`'s embedded branch, which **starts a server inside `D4Runner`'s own process** — but the built `D4Runner.deps.json` names the server assembly and no catalog store at all, so that route fails with error 115107. This is a real latent defect in a dormant path on a compatibility surface, not a tripwire.

Not filed as a new ticket: the site-claim grep over the open stages found `tickets/implement/2-tool-d4runner-shim.md`, which already owns that program and that `.csproj`, so it is **an arm of that ticket** — the three store project references, plus the fix for the class rather than the instance (replace `HostProgramTest`'s hand-written second list with the invariant behind it: every program in the layout whose dependency file names the server assembly must name every shipped store), plus the migration-note wording. `D4Runner.deps.json` was added to the *layout* list here, which passes (measured against the built layout), with a comment at the second list saying why its entry waits for that arm.

### Tripwires parked

- `src/hosts/Cli/ScriptResultWriter.cs`, on `JsonScriptResultWriter.Read` — a greppable `NOTE:` where the implementer had the reasoning only in prose: this is the one place the two output formats can drift apart, the flow it copies has not changed since 3.1, and if it ever does the fix is to lift the batch walk into `DAE.Client` so both formats call one copy, not to edit this one to match. It names the new parity case as what notices the drift.
- `src/hosts/Cli/D4Commands.cs`, on `RejectSwitchShapedValues` — added to the existing `NOTE:`: on a platform whose absolute paths begin with `/`, no absolute path can be given positionally either. Fine here because non-Windows hosting of the server is an explicit non-goal of the plan ("do not make it harder, do not chase it"), and recorded so the next reader does not have to re-derive that it was considered.

### Nothing to report

- **No pre-existing failures met.** The only skips in every run were the three `MSSQLTextParameterTest` cases that need `DATAPHOR_TEST_MSSQL`, which is their documented condition.
- **No accepted-tradeoff `NOTE:` was overridden.** The sites touched carry none; the two `NOTE:`s already there are tripwires, and both were extended rather than contradicted.
- **No compatibility surface changed.** No D4 semantics, no registered class name, no existing assembly name, no file format, no error code, no WCF contract, no default port and no on-disk layout. The four older programs are untouched, which is why the migration entry needs nothing beyond what the implement stage wrote.

## What a later ticket may still want

Carried forward from the handoff's honest list, re-checked and still true, none of it past the filing bar:

- `--alias` and `--encrypted-password` are covered at parse level only. Exercising a saved alias by name creates the machine's and the user's alias folders (known defect **K18**), and producing a valid encrypted password means reaching `SecurityUtility`, which would also pin that encoding. Both are worth doing in the ticket that next needs them, and neither is a defect today.
- An empty script yields one empty statement batch, not none. The JSON then carries one batch and no errors. That is the parser's behaviour, it is a success, and the test asserts the success rather than the count.
- Ctrl+C during a long run, and two `--in-process` processes against one instance directory, are both by inspection. Terminating the process releases the store file either way, so the hook only makes the stop a clean one.
- JSON string escaping is the `Utf8JsonWriter` default, so non-ASCII arrives as `\uXXXX`. That is valid JSON and safe through any console code page; the user's guide says to read values with a parser. Switching to the relaxed encoder would trade that safety for readability, and should be a decision rather than a drift.

## Commands run in the review

```
dotnet build Dataphor.slnx                                     0 errors (Dataphor.Cli: 0 warnings)
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Cli|FullyQualifiedName~HostProgramTest|FullyQualifiedName~OutOfProcess"
                                                               54 passed, 3 skipped, 1 m 25 s
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Cli|FullyQualifiedName~HostProgramTest"
                                                               51 passed, 3 skipped, 1 m 16 s (49 before this pass)
dotnet test ... --filter "FullyQualifiedName~AnExpressionNamingAnObject"   failed with the fix reverted, as a reproduction must
python tools/docs-size-check/check_size.py                     17 files, 0 over the limit
python -m unittest discover -s tools/docs-size-check            7 tests, OK
python tools/docs-link-check/check_links.py docs               3834 links, 0 errors
python -m unittest discover -s tools/coverage-report           15 tests, OK
```

One ring wider than the implement stage, as the project's stage rule asks: its own filters plus `OutOfProcess*`, the neighbouring fixtures over the same client stack (`DataSession`, `ScriptExecutionUtility`) that a regression here would show up in. The full suite is CI's, on the push after this stage.
