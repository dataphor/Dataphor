# Command-line tools

The programs a deployment runs from a prompt or a script, which of them is being added to and which are kept unchanged, how each one reaches a server, and what their exit codes mean. Part of the [Dataphor architecture](../architecture.md); what each command group of the new tool does is in [command-groups.md](command-line-tools/command-groups.md), and the two ways any of them reaches a server in [connecting.md](command-line-tools/connecting.md).

## The programs

The runtime layout's `bin\` holds seven executables. Two render user interfaces and belong to other pages: `WindowsClient.exe`, which renders an application's forms, and `Dataphoria.exe`, the development environment. The remaining five are the deployment and administration programs, and four of them are 3.1's, with their names, switches and behaviour unchanged, because existing scripts, shortcuts and service registrations name them:

| Program | What it does |
|---|---|
| `DAEServer.exe` | Hosts an instance in a console session. Switches: `-i`, `-u`, `-r`, `-n <instance>` |
| `DAEService.exe` | The same program under the name a Windows service registration carries |
| `D4Runner.exe` | Runs one D4 script against a server. Switches are `/Name:value` |
| `DAEConfigUtil.exe` | Windows tray tool that edits the machine's instance list and controls the service |

The fifth, `dataphor`, is the one new commands are added to. It is a single program with a tree of commands, built on the `System.CommandLine` package; `src/hosts/Cli/` is its project, assembly and executable `dataphor`, root namespace `Alphora.Dataphor.Cli`. The surface it carries today is `dataphor d4 run`, `dataphor d4 eval`, `dataphor d4 repl`, the six `dataphor server` verbs, the three `dataphor catalog` verbs and the four `dataphor library` verbs; the plan's [WS10](../modernization-plan.md#ws10-utilities-and-developer-tooling) section lists the command group that follows (`docs`) and the work item that adds it. What each group does, one page per group, is under [command-groups.md](command-line-tools/command-groups.md).

The split of responsibility inside the project is the shape every later command group follows:

- `CommandLine.cs` builds the command tree, and is the one thing a test needs in order to parse a command line without starting a process.
- `ConnectionOptions.cs` holds the switches that say *which server*, the conflicts between them, and the code that turns them into a session — one set for every command that connects, so a later group takes the same ones.
- `D4Commands.cs` is the `d4` group, `ServerCommands.cs` the `server` group, `CatalogCommands.cs` the `catalog` group and `LibraryCommands.cs` the `library` group; a later group is a file beside them.
- `ScriptResultWriter.cs` holds the output formats.
- `Program.cs` is the entry point and the exit-code contract.

## Output formats

`--output text`, the default, is the padded-column table with a dashed rule and a row count that `ScriptExecutionUtility` produces. That is deliberate reuse rather than a reimplementation: it is the format this product's script output has always had, and it is what Dataphoria's results pane shows, so a person comparing the two sees the same thing.

`--output json` writes one JSON document on standard output and nothing else there: an object for a script result, a catalog check or a library test run, an array for the instance and library listings. Its values are the **display text** D4 already produces for them - the same text the other format shows - and not typed JSON. A D4-to-JSON mapping does exist in the `System.Internet` library, but using it would mean typed output only against a server that has that library registered. Both shapes are in the [user's guide](../users-guide/command-line-tools.md#machine-readable-output).

The object describes what the *script* did, which puts one boundary on that promise: a failure before the script runs - a connection that could not be opened, an engine that would not start, a script file that is not there - is reported on standard error alone and leaves standard output empty. The exit code is the contract either way.

The two formats sit behind one interface, and the seam is at *run the script and write what it produced* rather than at *format a result that has already been read*, because the two formats need different things from the engine. The text format needs the text that `ScriptExecutionUtility` builds; the machine-readable format needs the columns and the rows themselves, which that code does not hand out, so it walks the script's batches and reads the cursors itself - with the same prepare, the same give-up-after-a-compiler-error rule and the same single catch around the whole script, so that a run-time error ends a script the same way in both formats.

**Both streams are UTF-8, set once in `Program.Main`.** The console's own code page is the wrong encoding for a program whose output is read back: measured 2026-11-30, before this was set, `catalog export` with standard output redirected wrote the emitted D4 in code page 850, so an e-acute left as one byte and a euro sign as a question mark - a character destroyed rather than reported - while the same export's `--output-file` wrote UTF-8 and the two disagreed on their own bytes. No byte-order mark: a mark at the head of a redirected stream is a byte the caller did not ask for, and one a D4 script fed back to `catalog rebuild --script` would carry into its first batch. It is set in `Main` and not in the `Run` the fixtures call, because the code page belongs to the process and a test must not change the test host's; the setter raises where there is no console to set one on, which is nothing to report. Standard input is left alone - the only thing read from it is the word `yes`.

## Exit codes and streams

0 ran and succeeded, 1 ran and failed, 2 the command line could not be understood; the [user's guide](../users-guide/command-line-tools.md#exit-codes) tabulates what falls under each.

Telling 1 and 2 apart takes a little care, because the parser does not: invoking a parse result returns 1 both for a usage error of its own and for a command that ran and failed. So the program parses first, and where the parse carries errors it invokes the result anyway - which is what makes the library print its own diagnostics and the help block - and then returns 2. `--help` and `--version` produce no errors and still return 0.

Results go to standard output and every error and warning to standard error, with one exception that is left as it is: `System.CommandLine` splits its own usage diagnostics across both streams. A caller therefore reads the **exit code**, never the streams, to decide whether a command worked.

Every refusal is a parse error rather than a check inside a command, which is what makes it exit 2. That covers more than misspellings: a positional value that looks like a switch (the parser would otherwise bind an unrecognized option to a free positional and run the command), more than one way of giving a script at once, both forms of the same password, and `--in-process` beside an option that only means something against a server somewhere else. Each of those would otherwise be ignored in silence, and an operator who believes they ran against the server when they ran against an empty local engine has no way to tell from the output.
