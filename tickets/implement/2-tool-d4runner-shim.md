description: The script-running tool keeps its name, its switches and its output exactly as they are, but the 1,461-line general-purpose argument parser copied into this repository years ago is replaced by a small one that handles only this tool's own switches. It also fixes a second problem in the same program: pointing it at a saved connection that runs the database inside the tool itself no longer works, because the tool no longer ships one of the files it needs.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/D4Runner/CommandLineArguments.cs (deleted), src/hosts/D4Runner/D4RunnerCommandLine.cs (new), src/hosts/D4Runner/D4Runner.cs, src/hosts/D4Runner/D4Runner.csproj, tests/DAE.Server.Tests/D4RunnerCommandLineTest.cs (new), tests/DAE.Server.Tests/HostProgramTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, docs/modernization-plan.md, docs/migration-notes.md
difficulty: medium
----
# Retire the vendored argument parser behind `D4Runner.exe`

`src/hosts/D4Runner/CommandLineArguments.cs` is 1,461 lines of a general-purpose, reflection-driven command-line parser copied into this tree from a sample years ago. One program uses it, for eleven switches. It is also the last copy: the one in `DAEServer` was deleted by `host-generic-host` because nothing there called it.

It is known defect **K23** in the plan: the file uses `field` as an identifier inside a property accessor, which became a keyword in C# 14, so it did not compile with the .NET 10 default language version. `ui-client-layering` patched the two sites to get the project building and recorded that replacing the parser outright is WS10's work. This is that work.

**This ticket changes no behaviour an existing script can see.** `D4Runner.exe` keeps its name, every switch it accepts, every default, its console output word for word, and its exit codes. That is the whole point: the plan's target keeps `D4Runner` as a thin compatibility shim for the scripts and scheduled tasks that call it.

## Why `D4Runner` keeps its own implementation rather than calling the new tool

The obvious shape would be to make `D4Runner.exe` a one-line forward to `dataphor d4 run`. It is the wrong shape, and the reason is worth recording at the site:

`D4Runner`'s console output **is** the compatibility surface — scripts grep it, and operators read it. `dataphor d4 run`'s output is not frozen and will change as later WS10 tickets add to it. Forwarding would tie a frozen surface to a tool we expect to keep changing, and the first change to the new tool's output would be a silent break of the old one.

So `D4Runner.cs` keeps the body it has — it already connects with `DataSession` and executes with `ScriptExecutionUtility`, which is the same shared code the new tool uses — and only its parser is replaced. The duplication that leaves is about twenty-five lines of alias construction, in two programs whose options differ anyway (the new tool has an in-process mode and output formats this one does not). That is the accepted tradeoff; record it as a `NOTE:` at the top of the new parser file so the next reader does not re-propose the forward.

Consequently this ticket has **no prereq**: it does not need `tool-cli-skeleton` to have landed.

## The grammar that must be preserved

Read off the vendored parser (verified by reading `CommandLineArguments.cs` and `D4Runner.cs`, 2026-11-30). Every one of these is a behaviour a script could be relying on:

- A switch is introduced by `-` **or** `/`. The name runs to the first `:`, `+` or `-` after the first character.
- `name:value` gives a value. `name` alone gives a null value, which is valid **only for a boolean**, where it means true. `name+` means true and `name-` means false, for a boolean only.
- An empty value is never valid: `/File:` is an error.
- Names are matched **case-sensitively** and with ordinal comparison (the map is a plain `Hashtable`).
- Each switch also has an implicit **one-letter short name**, the first letter of its name, granted only where it does not collide with an already-claimed name — long names are all claimed first, then the short names in field order, and a colliding one is dropped rather than reassigned. The eleven switches are, in declaration order: `AliasName`, `Host`, `Instance`, `Port`, `File`, `User`, `Password`, `PasswordEncrypted`, `Quiet`, `Options`, `Prompt`. So `A`, `H`, `I`, `P`, `F`, `U`, `Q` and `O` are reachable short names and `Password`, `PasswordEncrypted` and `Prompt` have none, because `P` was taken by `Port`. **Do not take this list on trust** — it depends on the order `Type.GetFields` happens to return, which the runtime does not guarantee. Measure it, and let the characterization test below be the record.
- An argument beginning with `@` names a **response file** whose contents are lexed into further arguments and parsed as if they had been on the command line.
- Anything else is the **default argument**: the D4 script text itself.
- `/?` prints the generated usage text. Giving an unrecognized switch, or a bad value, prints an error to standard error and then the usage text to standard output, and the program exits 1 without connecting.
- `Options` is an enumeration (`ScriptExecuteOption`), parsed case-insensitively by name.
- `Port` is an integer; a value that does not parse is an error.
- A switch given twice is a duplicate error.
- Defaults: `AliasName` empty, `Host` `localhost`, `Instance` `Dataphor`, `Port` 0, `User` `Admin`, `Password` empty, `PasswordEncrypted` **true**, `Quiet` false, `Options` `ShowSuccessStatus`, `Prompt` false.

Two details of `D4Runner.cs` that stay as they are: the `[STAThread]` attribute on the entry point (harmless in a console program, and removing it is a behaviour change nobody asked for), and `/Prompt` reading a key from standard input at the end.

## How to do it safely

**Write the characterization test first, against the vendored parser, and keep it green across the swap.** This is a re-hosting of a subsystem whose behaviour is the specification, which is exactly the case the project's testing rule says owes a characterization test.

To make that possible, the parse has to be reachable without running a script. Split `D4Runner.cs` so that parsing produces a settings object and `Run()` takes it:

```
public sealed class D4RunnerCommandLine
{
    public static bool TryParse(string[] args, D4RunnerSettings settings, TextWriter errors);  // false on any error
    public static string Usage { get; }
}
```

`D4RunnerSettings` carries the eleven values with their defaults. The eleven public fields of the current `D4Runner` class are what the vendored parser wrote into by reflection, so moving them onto a settings type is also what lets `NoWarn 649` come out of `D4Runner.csproj` — that suppression exists only because the parser assigned those fields by reflection and the compiler could not see it. Drop it and check the build is still clean.

Order of work:

1. Add `D4RunnerSettings` and `D4RunnerCommandLine`, with `TryParse` delegating to the vendored parser for now.
2. Write `D4RunnerCommandLineTest` over `TryParse` and record what the vendored parser actually does for every bullet above — including the short names it really grants.
3. Replace `TryParse`'s body with a parser for this grammar alone, about ninety lines.
4. Delete `CommandLineArguments.cs` and its `Compile` entry, and the `using CommandLine;` in `D4Runner.cs`.
5. Confirm the test is still green with no assertion changed. **A changed assertion is a changed compatibility surface** — if one has to change, stop and say so in the handoff rather than editing it.

## The usage text

`Parser.ArgumentsUsage` generates `D4Runner`'s help from the attributes and wraps it to the console width. Reproducing that generator is not worth ninety more lines. Capture what the current program prints — run `D4Runner.exe /?` from the built layout and keep the text — and make `Usage` a constant string holding it, with the `HelpText` strings unchanged. One of the test's cases is that `/?` prints that text and exits 1, so the string cannot drift unnoticed.

The one thing that does change: the generated text was wrapped to the **running console's** width, and a constant is wrapped once. Wrap it at 80 columns, note it in the migration entry, and do not try to re-wrap at run time.

## Edge cases & interactions

- **A response file that does not exist, is empty, or contains quoted arguments with escapes.** The vendored lexer has its own quoting rules. *Test*: a response file with a quoted script containing spaces, an empty one, and a missing one (which is an error, not silence). This is the part of the grammar most likely to be got wrong by a rewrite and least likely to be noticed.
- **A response file that names another response file.** The vendored parser recurses with no depth limit, so a file naming itself loops for ever. Keep the recursion, add a depth limit, and report an error past it. *Test* with a self-naming file — and note it in the handoff as a defect fixed along the way rather than behaviour preserved.
- **`-` as the first character of a value**: `/Instance:-x`. The name ends at the first `:`, `+` or `-` **after position 0**, so `/Instance:-x` finds `:` first and the value is `-x`. But `/Quiet-` and `/Qu-iet` behave differently from each other. *Test* both.
- **A switch name that is a prefix of another** (`/P` versus `/Port`, `/Pa` which matches nothing). There is no prefix matching — only exact long names and the one-letter short names. *Test* that `/Pa:x` is an error.
- **Case.** `/file:x.d4` is an error, `/File:x.d4` works. This surprises people and is nonetheless the behaviour to keep. *Test*, and say so in the migration entry.
- **An argument of zero length** (`""` on the command line). The vendored loop skips it. *Test*.
- **The script as both the default argument and `/File:`.** `D4Runner.cs` reads the file over the top of the default argument, so the file wins. *Test* — this is behaviour, not an error.
- **Two default arguments.** The second is a duplicate error. *Test*.
- **`Options` given an unknown name**, and given a combination (`ShowPrepareTime, ShowExecutionTime`). `Enum.Parse` accepts a comma-separated list for a flags enumeration. *Test* one of each.
- **Interaction with the layout and the coverage report:** none. The assembly name, the project file name and the layout entry are unchanged, and no new assembly appears.
- **Interaction with `tool-cli-skeleton`:** none at build time. If both are in flight, the only shared file is `docs/migration-notes.md`.

## Tests

One fixture, `tests/DAE.Server.Tests/D4RunnerCommandLineTest.cs`. It needs a project reference from `DAE.Server.Tests` to `D4Runner.csproj`, which it does not have today. No server and no engine: every case is a parse.

Run, and name in the handoff: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~D4RunnerCommandLine"`, and one by-hand check that the built `D4Runner.exe` in the layout still runs a one-line script against a server, with `/Quiet-` and with `/Quiet+`, and prints what it printed before.

## Second arm: `D4Runner.exe` cannot host an embedded alias on .NET 10

Found by the `tool-cli-skeleton` review (2026-11-30), in the same project and the same `.csproj` this ticket edits, so it rides along rather than becoming a ticket of its own. It is a defect, not a refactor — but it is in a dormant path, which is why nothing has reported it.

**What happens.** `/AliasName:<name>` is handed to the client's `DataSession.AliasName`. Where the saved alias is an in-process alias marked embedded, the client starts a Dataphor engine inside `D4Runner`'s own process; that engine resolves its catalog store from a class name, by simple name. On .NET 10 an assembly beside the executable that the executable's dependency file does not name cannot be loaded that way. Measured: the built `D4Runner.deps.json` names the server assembly and **no catalog store at all**, so that route fails with error 115107 — the same failure the other four server-hosting programs each have store project references to prevent. In 3.1 it worked, because .NET Framework probed the folder.

**The fix, which is the same one every other program here has.** Give `src/hosts/D4Runner/D4Runner.csproj` project references to all three store projects (`Store.SQLite`, `Store.MSSQL`, `Store.PGSQL`), for the reason `DAEServer.csproj` and `src/hosts/Cli/Dataphor.Cli.csproj` both record at their own reference blocks, and copy that comment rather than writing a new one.

**And close the class, not just this instance.** `tests/DAE.Server.Tests/HostProgramTest.cs` keeps two hand-written lists of dependency files, and this defect is exactly a program being in the first and missing from the second. The review added `D4Runner.deps.json` to the first (it passes) and left a comment at the second saying why it is not there yet. Replace the hand-written second list with the invariant behind it: **every program in the layout whose dependency file names the server assembly must also name every shipped catalog store.** Derive it by reading each dependency file in the first list, and the hole cannot come back for the next program someone adds. The comment the review left at that list says the same thing and comes out with it.

**What to add to the migration entry.** `D4Runner.exe`'s shipped file list gains the three store assemblies — which the folder already holds, because the server ships them — and an in-process alias works through `D4Runner` again. No switch, no output and no exit code changes.

**How to verify.** The derived invariant above is the regression guard. For the behaviour itself, a by-hand check is enough and a test is not worth a saved alias in a machine-wide list (known defect K18): create an embedded in-process alias, run a one-line script through `D4Runner.exe /AliasName:`, and say in the handoff what it printed before the fix and after.

## TODO

- Add `D4RunnerSettings` and `D4RunnerCommandLine.TryParse`, delegating to the vendored parser; move the eleven fields off `D4Runner` and point `Run()` at the settings object.
- Add the project reference and write `D4RunnerCommandLineTest` against that delegating parser, covering every bullet of *The grammar* and every bullet of *Edge cases*; record the short names the parser really grants.
- Capture `D4Runner.exe /?` from the built layout and make it the `Usage` constant, wrapped at 80 columns.
- Replace `TryParse`'s body with the purpose-built parser; add the response-file depth limit.
- Delete `CommandLineArguments.cs`, its `Compile` entry, the `using CommandLine;` and the `NoWarn 649` property; confirm the build is still warning-clean for this project.
- Add the `NOTE:` at the top of `D4RunnerCommandLine.cs` recording why this program does not forward to `dataphor d4 run`.
- `docs/migration-notes.md`: one entry under *Platform and deployment* — the switches, defaults, output and exit codes are unchanged; the help text is now wrapped at a fixed 80 columns instead of the console's width; a response file naming itself is now an error instead of a hang.
- `docs/modernization-plan.md`: the K23 row's status and ticket column — it currently names `tool-cli-skeleton` as the owner of the replacement; correct it to this slug and record that the vendored file is gone.
- **Second arm:** give `D4Runner.csproj` the three catalog store project references, with the comment the other host projects carry.
- **Second arm:** in `HostProgramTest`, replace the hand-written `_serverProgramDependencyFileNames` list with the derived invariant (every layout program whose dependency file names the server assembly names every shipped store), and delete the review's comment at that list.
- **Second arm:** fold the `D4Runner` change into this ticket's migration entry, and record the by-hand check of an embedded in-process alias through `D4Runner.exe`.
