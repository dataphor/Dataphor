description: A single new command-line program for Dataphor, starting with two commands: run a D4 script, and evaluate a D4 expression — either against a server that is already running or against an engine the program starts inside itself.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/Dataphor.Cli.csproj (new), src/hosts/Cli/Program.cs (new), src/hosts/Cli/CommandLine.cs (new), src/hosts/Cli/ConnectionOptions.cs (new), src/hosts/Cli/D4Commands.cs (new), src/hosts/Cli/ScriptResultWriter.cs (new), Directory.Packages.props, Dataphor.slnx, tools/layout/Layout.csproj, tools/coverage-report/areas.json, tests/DAE.Server.Tests/HostProgramTest.cs, tests/DAE.Server.Tests/CliD4CommandTest.cs (new), tests/DAE.Server.Tests/CliCommandLineTest.cs (new), tests/DAE.Server.Tests/DAE.Server.Tests.csproj, docs/architecture/command-line-tools.md (new), docs/architecture.md, docs/users-guide/command-line-tools.md (new), docs/users-guide/README.md, docs/migration-notes.md, AGENTS.md
difficulty: medium
----
# The `dataphor` command-line program, and its `d4` commands

The first of WS10's work items. It creates the program every later WS10 ticket adds commands to, and gives it the two commands an operator needs first: running a script and evaluating an expression.

Nothing about the existing tools changes here. `D4Runner.exe`, `DAEServer.exe`, `DAEService.exe` and `DAEConfigUtil.exe` keep their names, their switches and their behaviour; `tool-d4runner-shim` is the ticket that retires the vendored argument parser behind `D4Runner.exe`, and it does not depend on this one.

## The program

A new project, `src/hosts/Cli/Dataphor.Cli.csproj`, assembly and executable **`dataphor`**, root namespace `Alphora.Dataphor.Cli`, `net10.0`, `OutputType` `Exe`. The executable's name is the command an operator types, so it is lower case and matches the documentation; the assembly name is new, so it is not a compatibility surface.

It goes in the runtime layout's `bin/` beside the other programs, which means five wiring points, every one of which has a check that fails if it is missed:

- `Dataphor.slnx`, in the `/hosts/` folder with the other four host projects.
- The Bin list of `tools/layout/Layout.csproj`.
- The `reported` list of `tools/coverage-report/areas.json` (the assembly name, `dataphor`): an assembly on no list makes the coverage report suppress itself and exit 1.
- Both program lists in `tests/DAE.Server.Tests/HostProgramTest.cs` — `_layoutProgramDependencyFileNames` and `_serverProgramDependencyFileNames` — with `dataphor.deps.json`. The second list is the one that requires the program to name every catalog store it can load, so the project references all three store projects for the reason `DAEServer.csproj` records: on .NET 10 an assembly beside the executable that the executable's `.deps.json` does not name cannot be loaded by simple name, and the server resolves its catalog store from a class name with `Type.GetType`.
- `AGENTS.md`: the `src/hosts/…` row of the layout table, the **Converted so far** paragraph, and the runtime-layout paragraph's list of executables in `bin/`.

### References

`Base`, `DAE`, `Server` (for `ServerConfiguration`, `InstanceManager` and `Server.Server`), `DAE.Client` (for `DataSession`, the aliases and `ScriptExecutionUtility`), and `Store.SQLite`, `Store.MSSQL`, `Store.PGSQL` for the reason above. Also `PackageReference CoreWCF.NetTcp` and `FrameworkReference Microsoft.AspNetCore.App`, declared for the same reason `DAEServer.csproj` and `DAE.Host.csproj` declare them: a project that gets `CoreWCF.NetTcp` only through a project reference reports the package-audit warning `NU1902`, and declaring the package lets NuGet substitute the in-box ASP.NET Core 10 assemblies. Do not reference `DAE.Host` here — `tool-cli-server-commands` adds that when it needs `ServiceUtility` and `DataphorHost`.

### The argument parser

`System.CommandLine` **3.0.0**. Measured 2026-11-30: it is MIT-licensed, published by Microsoft, has a `net10.0` asset with no package dependencies at all (only the `netstandard2.0` asset depends on `System.Memory`), and a `net10.0` project that references it restores and builds with 0 warnings — no `NU19xx`. Add it to `Directory.Packages.props` with a comment recording those facts, in the style the other entries use.

The API of this version, confirmed by compiling against it:

```csharp
Option<string> file = new Option<string>("--file", "-f") { Description = "…" };
Argument<string> script = new Argument<string>("script") { Arity = ArgumentArity.ZeroOrOne };
Command run = new Command("run", "…");
run.Options.Add(file);
run.Arguments.Add(script);
run.SetAction(parseResult => { return exitCode; });
RootCommand root = new RootCommand("…");
root.Subcommands.Add(d4);
return root.Parse(args).Invoke();
```

`--help`, `-h`, `-?` and `--version` come with `RootCommand` and need no code.

## Command surface added here

```
dataphor d4 run  [<file>]  [connection options] [--script <text>] [--output text|json]
dataphor d4 eval  <expression>  [connection options] [--output text|json]
```

`d4 run` takes the script from the positional file name, or from `--script <text>`, or from standard input when the file name is `-`; exactly one of those three. `d4 eval` takes one D4 expression and prints its value.

### Connection options

One shared set, built once and reused by every later WS10 command, so that `dataphor catalog export` and `dataphor library test` take the same switches as `dataphor d4 run`:

| Option | Meaning |
|---|---|
| `--alias <name>` | An entry of the machine-and-user alias list (`AliasManager`). Used in preference to the four below when given. |
| `--host <name>` | Host name or address of a running server. Default `localhost`. |
| `--instance <name>` | Instance name. Default `Engine.DefaultServerName` (`Dataphor`). |
| `--port <n>` | Override the instance's port and bypass the listener. |
| `--user <name>` | Default `Admin`, which is the engine's built-in administrator. |
| `--password <text>` | Plain text. |
| `--encrypted-password <text>` | The already-encrypted form, which is what a saved alias and `D4Runner /Password` carry. Mutually exclusive with `--password`. |
| `--in-process` | Do not connect over the network: start an engine inside this process and use it directly. |
| `--library-directory <path>` | With `--in-process`: the library directories of the engine to start. Repeatable. |
| `--instance-directory <path>` | With `--in-process`: where the engine keeps its catalog and logs. |

Two connection shapes, one seam. Define one small type that yields an `IServerSession` and an action that tears it down, with these two branches:

- **Remote or alias** — a `DataSession` whose `Alias` is a `ConnectionAlias` built from `--host`, `--instance` and `--port`, or whose `AliasName` is `--alias`; `SessionInfo.UserID` from `--user` and `Password`/`UnstructuredData` from the password options; `Open()`; `ServerSession`.
- **In-process** — a `ServerConfiguration`, `ApplyTo` a new `Server.Server`, `Start()`, then `Connect(sessionInfo)` for the session. The configuration comes from `InstanceManager.GetInstance(<--instance>)` when that instance is in the machine's list, and otherwise from `ServerConfiguration.DefaultInstance(<--instance>)` with `--library-directory` and `--instance-directory` applied over it.

  Deliberately **not** through `InProcessAlias` and `ServerConnection`, although that path exists: its embedded branch calls `InstanceManager.GetInstance`, which throws `InstanceNotFound` for a name that is not in the machine's list, so it cannot serve `--in-process` against a directory an operator just named. Building the configuration here covers both cases in one place. Record this at the site.

  An in-process engine opens no port and registers nothing on the machine. Say so in `--help`: `--in-process` neither reads nor writes the machine's instance list unless `--instance` names an entry of it, and `DATAPHOR_INSTANCE_DIRECTORY` redirects the list the way it does for every other program.

### Output

`--output text` (default) is what a person reads. `--output json` is the machine-readable option the plan asks for: one JSON object on standard output, nothing else on standard output, errors still on standard error.

```
{
  "succeeded": false,
  "elapsedMilliseconds": 41.6,
  "batches": [
    { "index": 0, "kind": "statement", "elapsedMilliseconds": 12.1 },
    { "index": 1, "kind": "expression", "elapsedMilliseconds": 4.0,
      "columns": ["ID", "Name"], "rows": [["1", "John"], ["2", null]], "rowCount": 2 }
  ],
  "errors": [ { "batch": 2, "severity": "error", "message": "…", "cause": "…" } ]
}
```

Values are rendered as the **display form** D4 already produces for them — the same text the `text` output shows, with `null` for a column that has no value — not as typed JSON. A D4-to-JSON type mapping exists in the tree (`libraries/System.Internet/Source/JSONObjectConveyor.cs`) but it lives in a library, so using it would mean the tool could only produce typed output against a server with `System.Internet` registered. Say this in the user guide and leave a tripwire at the site: `// NOTE: JSON values are D4 display text, not typed; if a caller needs typed values, System.Internet's JSONObjectConveyor is the mapping to lift out of that library.`

`text` output keeps the shape `ScriptExecutionUtility` produces (padded columns, a dashed rule, the row count) because that is the format this product's script output has always had and a person reading it is comparing with Dataphoria's results pane.

### Exit codes and streams

- **0** — the command ran and succeeded.
- **1** — the command ran and failed: a D4 compile or run-time error, a connection that could not be opened, a file that could not be read.
- **2** — the command line could not be understood.

`Invoke()` returns 1 for a usage error of its own, which does not distinguish the two, so `Program.Main` parses first and checks the result: parse into a `ParseResult`, and when its `Errors` collection is not empty, invoke it anyway so the library prints its own diagnostics and then return 2; otherwise return what `Invoke()` returns. `--help` and `--version` produce no errors and still return 0.

Results go to standard output; every error message and every warning goes to standard error. Measured 2026-11-30: `System.CommandLine` itself splits its usage diagnostics across both streams (the "was not matched / did you mean" line and the help block to standard output, the "Unrecognized command or argument" line to standard error). Leave that as it is rather than fighting the library, and say in the user guide that a caller should read the **exit code**, not the streams, to decide whether a command worked.

## Edge cases & interactions

Each one says how it is verified. "By inspection" means no test: a reviewer reads the code at the named site.

- **An unrecognized option is silently taken as the script.** Measured 2026-11-30 and the trap that decides the argument shape: with one free `ZeroOrOne` positional, `dataphor d4 run --nope` binds `--nope` as the positional value and exits **0**. A typo would be executed as D4. *Verified by a test* (`CliCommandLineTest`): a validator on each positional rejects a value that begins with `-` or `/` and tells the caller to use `--` or `--script`; the same command then exits 2. With a second positional present the library reports it properly (measured), so this validator is the whole fix.
- **More than one script source.** The positional file, `--script` and `-` given together, or none of them given. *Test*: each combination exits 2 with a message naming the three ways.
- **`--password` and `--encrypted-password` together**, and `--alias` together with `--host`/`--port`. *Test* for the first (it decides which field of `SessionInfo` is written, so getting it wrong sends a password the server cannot read); `--alias` wins over the host options, which matches `D4Runner`, and is checked *by inspection* plus the help text.
- **`--in-process` with options that only make sense remotely** (`--host`, `--port`, `--alias`), and the reverse (`--library-directory` without `--in-process`). *Test*: exits 2 naming the conflict. Silently ignoring them is how an operator comes to believe they ran against the server when they ran against an empty local engine.
- **An in-process engine must be stopped on every path**, including a D4 error, a JSON write failure and Ctrl+C. A server left running holds the catalog store file open and the next run fails to start. *By inspection* of the `try`/`finally`, plus one *test* that runs a script which raises an error in-process and asserts the catalog directory can be deleted afterwards.
- **An in-process engine writes into its library directory** (creates `General/`, may rewrite `.d4l` files). Every test here therefore points `--library-directory` at a directory of its own under the run folder, never at the runtime layout — the rule in `AGENTS.md`. `tests/TestFixtures`' `TestInstanceLayout` and `TestEnvironment.NewDirectory` already do this. *By inspection* of the tests.
- **Standard input that is closed or redirected.** The `-` file name with no input reaching end of file must not hang for ever; an empty standard input is an empty script, which is a success with no batches. *Test*.
- **A script file with a byte-order mark, and one in UTF-16.** `D4Runner` reads with a plain `StreamReader`, which detects both. Read the same way, so a file that worked with `D4Runner` works here. *Test* with one UTF-8-with-mark file.
- **A batch that returns a table with zero columns, and one with zero rows.** `ScriptExecutionUtility`'s result builder indexes the first column's first row for the header, so a zero-column result is a boundary in code the CLI calls. *Test*: a zero-column and a zero-row result through the JSON writer, which must emit an empty `columns` array rather than throw.
- **A column value whose `ToString` throws.** `ScriptExecutionUtility` substitutes `<error retrieving value: …>`; the JSON writer must pass that through as a string rather than treating it as a failure. *By inspection*.
- **Compiler warnings are not errors.** `ScriptExecutionUtility.ContainsError` returns false for a list that holds only compiler exceptions at warning level. A script that only warns exits **0** and the warnings go to standard error. *Test* — this is the one piece of branching logic in the exit-code decision.
- **Interaction with the three catalog stores.** An in-process run against an instance whose `catalogstoreclassname` names the SQL Server or PostgreSQL store needs that store's assembly loadable, which is what the project references and `HostProgramTest` checks. *Verified by the existing `HostProgramTest` cases* once `dataphor.deps.json` is in both lists; no new test.
- **Two `dataphor` processes against one in-process catalog directory.** The second fails to start on a locked store. That is the engine's existing behaviour and the right one; the CLI must report it as an error with the directory named rather than a stack trace. *By inspection*.
- **`dataphor` with no arguments** prints help and exits 2 (measured: the library prints "Required command was not provided." and the help block). *Test*.

## Tests

Two fixtures in `tests/DAE.Server.Tests`, which already references `DAE.Client`, `Server` and the three stores; add a project reference to `Dataphor.Cli.csproj` (an `Exe` project referenced by a test project is ordinary — the referenced program's entry point is not an entry point for the test host).

- `CliCommandLineTest` — the parse-level decisions above, by building the root command and parsing, with no server and no engine. These pin the specification's branching: which switch combinations are refused, and with which exit code.
- `CliD4CommandTest` — the two commands against a `HostedInstance` on a reserved loopback port (the remote branch) and against an in-process engine with a library directory of its own, with the console redirected: a statement, an expression returning a table, a script that errors, and the JSON output parsed back with `System.Text.Json`.
- No test for the wiring: the solution, layout, coverage-report and `HostProgramTest` entries each already have a check that fails without them.

Run, and name in the handoff: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Cli|FullyQualifiedName~HostProgramTest"`, and `python tools/docs-size-check/check_size.py` and the link check in `.github/workflows/docs.yml` for the two new documentation pages.

## Documentation

- **Architecture.** A new page `docs/architecture/command-line-tools.md`: what the programs in `bin/` are, which of them is the one being added to and which are kept for compatibility, the two connection shapes and where the configuration for each comes from, and the exit-code contract. It is a new page rather than text added to `docs/architecture/hosting-protocol-discovery.md`, which is at 1,270 of its 1,500-word limit (measured) and would be pushed over. Add the one-paragraph pointer to `docs/architecture.md` in the shape its other children have.
- **User guide.** `docs/users-guide/command-line-tools.md`: the command surface, every option, the exit codes, the JSON shape and its display-text limitation, and the sentence that the old programs still work. Link it from `docs/users-guide/README.md`. `docs-admin-guide` (WS8) will reference this page rather than repeat it.
- **Migration note.** A new program and a new assembly name is something a deployment notices, and so is the fact that the old ones are unchanged: one entry under *Platform and deployment* in `docs/migration-notes.md`.

## TODO

- Add `System.CommandLine` 3.0.0 to `Directory.Packages.props` with the measured facts in its comment.
- Create `src/hosts/Cli/Dataphor.Cli.csproj`: `net10.0`, `Exe`, assembly `dataphor`, root namespace `Alphora.Dataphor.Cli`, explicit `Compile` items, `DefineConstants` set outright (`TRACE`, plus `DEBUG;TRACE` in Debug), the references and the framework reference above. No `OutputPath`, no version or signing properties.
- `Program.cs`: the entry point parses, returns 2 on a parse error, otherwise what invoking the parse result returns.
- `CommandLine.cs`: builds the root command and the `d4` group; one public method a test can call to get the root command.
- `ConnectionOptions.cs`: the shared options, their validation, and the two-branch session factory with its teardown.
- `D4Commands.cs`: the two commands over `ScriptExecutionUtility`.
- `ScriptResultWriter.cs`: the text and JSON writers behind one interface.
- Wire the five places listed under *The program*, and add the `AGENTS.md` paragraphs.
- Write the two sets of tests; build and run the filters named above.
- Write the two documentation pages, the `docs/architecture.md` pointer, the `docs/users-guide/README.md` link and the migration note.
- Mark the `tool-cli-skeleton` row of the WS10 work-item table in `docs/modernization-plan.md` **Done**, with what was built and what was deliberately left to the later WS10 tickets.
