# Command-line tools

The programs a deployment runs from a prompt or a script, which of them is being added to and which are kept unchanged, how each one reaches a server, and what their exit codes mean. Part of the [Dataphor architecture](../architecture.md).

## The programs

The runtime layout's `bin\` holds seven executables. Two render user interfaces and belong to other pages: `WindowsClient.exe`, which renders an application's forms, and `Dataphoria.exe`, the development environment. The remaining five are the deployment and administration programs, and four of them are 3.1's, with their names, switches and behaviour unchanged, because existing scripts, shortcuts and service registrations name them:

| Program | What it does |
|---|---|
| `DAEServer.exe` | Hosts an instance in a console session. Switches: `-i`, `-u`, `-r`, `-n <instance>` |
| `DAEService.exe` | The same program under the name a Windows service registration carries |
| `D4Runner.exe` | Runs one D4 script against a server. Switches are `/Name:value` |
| `DAEConfigUtil.exe` | Windows tray tool that edits the machine's instance list and controls the service |

The fifth, `dataphor`, is the one new commands are added to. It is a single program with a tree of commands, built on the `System.CommandLine` package; `src/hosts/Cli/` is its project, assembly and executable `dataphor`, root namespace `Alphora.Dataphor.Cli`. The surface it carries today is `dataphor d4 run` and `dataphor d4 eval`; the plan's [WS10](../modernization-plan.md#ws10-utilities-and-developer-tooling) section lists the command groups that follow (`server`, `catalog`, `library`, `docs`) and the work items that add them.

The split of responsibility inside the project is the shape every later command group follows:

- `CommandLine.cs` builds the command tree, and is the one thing a test needs in order to parse a command line without starting a process.
- `ConnectionOptions.cs` holds the switches that say *which server*, the conflicts between them, and the code that turns them into a session. One set of switches for every command, so that `dataphor catalog export` takes the same ones as `dataphor d4 run`.
- `D4Commands.cs` is the `d4` group; a later group is a file beside it.
- `ScriptResultWriter.cs` holds the output formats.
- `Program.cs` is the entry point and the exit-code contract.

## The two connection shapes

Every command that reaches a server gets a session one of two ways, behind one small seam (`ConnectedSession`, which carries the session and whatever has to be taken down with it).

**A server somewhere else.** A `DataSession` over a `ConnectionAlias` built from `--host`, `--instance` and `--port`, or over the name of a saved alias given with `--alias`. This is the shipped client stack reaching a real server over a socket, exactly as the Windows client does. With a port given, the client builds the service address from it; without one it asks the machine's listener where the named instance is.

**An engine inside this process.** With `--in-process`, the program constructs the engine itself (`Alphora.Dataphor.DAE.Server.Server`), applies a configuration to it, starts it and connects directly. No port is opened and nothing is advertised, because the configuration a `ServerConfiguration` applies to an engine carries no network settings at all: the name, the library directories, the instance directory, the catalog store and the device settings, and nothing else.

Where that configuration comes from matters for an operator. The machine's instance list is read to find `--instance`; where the name is in it, that entry is used, and where it is not, the default configuration for that name is, with `--library-directory` and `--instance-directory` applied over it. Nothing is written back to the list, which is what makes `--in-process` safe to point at a directory that no instance has been registered for. `DATAPHOR_INSTANCE_DIRECTORY` redirects which list is read, as it does for every other Dataphor program.

That configuration is built in `ConnectionOptions` rather than taken from an `InProcessAlias` through `ServerConnection`, although that route exists and the Windows client and Dataphoria both use it. Its embedded branch calls `InstanceManager.GetInstance`, which raises *instance not found* for a name that is not in the machine's list, so it cannot serve a request to start an engine over directories an operator has just named on the command line. Building the configuration in one place covers both cases.

Because `--in-process` starts a server, the program has the same constraint the other programs that host one have: it must be able to load any catalog store a configuration can name. On .NET 10 an assembly beside the executable that the executable's dependency file does not name cannot be loaded by simple name, and the engine resolves its catalog store from a class name, so the project references all three store projects. `HostProgramTest` in `tests/DAE.Server.Tests` keeps that list and the runtime layout in step.

## Output formats

`--output text`, the default, is the padded-column table with a dashed rule and a row count that `ScriptExecutionUtility` produces. That is deliberate reuse rather than a reimplementation: it is the format this product's script output has always had, and it is what Dataphoria's results pane shows, so a person comparing the two sees the same thing.

`--output json` writes one JSON object on standard output and nothing else on standard output. Its values are the **display text** D4 already produces for them - the same text the other format shows - and not typed JSON. A D4-to-JSON type mapping does exist in the tree, in the `System.Internet` library, but it lives in a library, so using it would mean the tool could only produce typed output against a server that has that library registered. The shape of the object is in the [user's guide](../users-guide/command-line-tools.md#machine-readable-output).

The object describes what the *script* did, which puts one boundary on that promise: a failure before the script runs - a connection that could not be opened, an engine that would not start, a script file that is not there - is reported on standard error alone and leaves standard output empty. The exit code is the contract either way.

The two formats sit behind one interface, and the seam is at *run the script and write what it produced* rather than at *format a result that has already been read*, because the two formats need different things from the engine. The text format needs the text that `ScriptExecutionUtility` builds; the machine-readable format needs the columns and the rows themselves, which that code does not hand out, so it walks the script's batches and reads the cursors itself - with the same prepare, the same give-up-after-a-compiler-error rule and the same single catch around the whole script, so that a run-time error ends a script the same way in both formats.

## Exit codes and streams

| Code | Meaning |
|---|---|
| 0 | The command ran and succeeded. A script that raised only compiler warnings succeeded |
| 1 | The command ran and failed: a D4 compile or run-time error, a connection that could not be opened, a file that could not be read |
| 2 | The command line could not be understood |

Telling 1 and 2 apart takes a little care, because the parser does not: invoking a parse result returns 1 both for a usage error of its own and for a command that ran and failed. So the program parses first, and where the parse carries errors it invokes the result anyway - which is what makes the library print its own diagnostics and the help block - and then returns 2. `--help` and `--version` produce no errors and still return 0.

Results go to standard output and every error and warning to standard error, with one exception that is left as it is: `System.CommandLine` splits its own usage diagnostics across both streams. A caller therefore reads the **exit code**, never the streams, to decide whether a command worked.

Every refusal is a parse error rather than a check inside a command, which is what makes it exit 2. That covers more than misspellings: a positional value that looks like a switch (the parser would otherwise bind an unrecognized option to a free positional and run the command), more than one way of giving a script at once, both forms of the same password, and `--in-process` beside an option that only means something against a server somewhere else. Each of those would otherwise be ignored in silence, and an operator who believes they ran against the server when they ran against an empty local engine has no way to tell from the output.
