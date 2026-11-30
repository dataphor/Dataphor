description: Review the replacement of the script-running tool's borrowed argument parser with a small one of its own, which must leave every switch, message and exit code exactly as they were, and the fix that lets the tool run a database inside itself again.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/D4Runner/D4RunnerCommandLine.cs (new), src/hosts/D4Runner/D4Runner.cs, src/hosts/D4Runner/D4Runner.csproj, src/hosts/D4Runner/CommandLineArguments.cs (deleted), tests/DAE.Server.Tests/D4RunnerCommandLineTest.cs (new), tests/DAE.Server.Tests/HostProgramTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
# Review: the vendored argument parser behind `D4Runner.exe` is gone

`D4Runner.exe` keeps its name, its eleven switches, their defaults, its console output, its error messages and its exit codes. What changed is what reads the command line: `src/hosts/D4Runner/CommandLineArguments.cs` (1,461 lines of a general-purpose reflection-driven parser copied from a Microsoft sample in 2002) is deleted, and `src/hosts/D4Runner/D4RunnerCommandLine.cs` (481 lines, 33 of them the help text held as a constant) parses this program's own switches and nothing else. K23 is closed and the file is gone from the tree.

The second arm, in the same project: `D4Runner.exe` could not start a server inside its own process at all — pointing `/AliasName` at a saved in-process alias marked *embedded* failed with error 115107 before running anything, because the program's dependency file named no catalog store. Fixed with the three store project references the other four server-hosting programs carry, and the hand-written list in `HostProgramTest` that let the hole exist is replaced by the invariant behind it.

## What to look at first

1. **`D4RunnerCommandLine.Split`, `Find`, `TryReadValue`** — the grammar. Every rule there was measured from the old parser and is pinned by a test case; the risk is a rule nobody thought to measure.
2. **`LexArguments`** — the response-file lexer, and the part of this work most likely to be subtly wrong (see *Known gaps*).
3. **The `NOTE:` at `ReadResponseFile`'s catch block** — the one behaviour kept although it looks like a defect. If you disagree with keeping it, that is a ticket, not an inline fix.
4. **`HostProgramTest.TheHostsDependencyFilesNameTheAssembliesTheServerLoadsByName`** — the derived invariant and its one recorded exception.

## How the "no behaviour change" claim was established

The characterization test was written **first, against the vendored parser**, with `TryParse` delegating to it; it ran green (28 cases). Then `TryParse`'s body was replaced by the purpose-built parser and the vendored file deleted, and the same fixture ran green again **with no assertion changed**. Two things about that sequence are worth knowing while reviewing:

- **One case could not be run against the old parser at all**: `AResponseFileThatNamesItselfIsAnError`. Under the vendored parser it took the whole test host down — `Test Run Aborted`, a stack overflow with hundreds of `CommandLine.Parser.ParseArgumentList` frames. That is the defect fixed along the way, so its expectation is new behaviour, not a characterization, and it says so at the site.
- **One case existed only during the vendored run and was deleted with that parser**: it asserted `D4RunnerCommandLine.Usage == CommandLine.Parser.ArgumentsUsage(typeof(D4RunnerSettings), 80)` and passed. That is the proof the captured help-text constant is character for character what the old generator produced. Nothing can re-run it now, which is a gap recorded below.
- **Referencing `D4Runner.csproj` from the test project collided with the Cli's `CommandLine` class** while the vendored `CommandLine` *namespace* still existed, so one line of `CliCommandLineTest.cs` was temporarily qualified and then reverted. `git status` shows that file unmodified; worth confirming.

**Two of the specifying ticket's stated expectations were wrong, and the measurement corrected them.** Both are now test cases, so if you believe the ticket rather than the test, read these first:

- `/Host+` is **not** an error. The name ends at the `+`, and for anything but a boolean the rest is simply the value — so `/Host+` sets the host to `"+"`. Only `/Port-` errors, and only because `-` is not a number. The ticket said both were bad-value errors.
- Quiet's `(short form /Q)` is **split across a line** in the help text (`...Default value:'-' (short` / `form /Q)`), because the text is wrapped at 80 columns. The usage assertions therefore search a whitespace-collapsed copy.

**The short names, measured rather than read off the declarations** (the old parser granted them in `Type.GetFields` order, which the runtime does not guarantee): `A`→AliasName, `H`→Host, `I`→Instance, `P`→Port, `F`→File, `U`→User, `Q`→Quiet, `O`→Options. `Password`, `PasswordEncrypted`, `Prompt` and the script have none — `Port` took `P` first. Every other letter, and every lower-case letter, is unrecognized; `TheShortNamesAreTheFirstLettersThatDidNotCollide` probes all 52 and asserts the whole table both ways.

## The one oddity kept deliberately

**A response file that cannot be opened is reported and the parse still succeeds.** The old parser's own catch block wrote `Error: Can't open command line argument file '…' : '…'` and then returned "no error", so `D4Runner @absent.rsp /Quiet+` prints the message and runs with the rest of the command line. That is preserved, with a `NOTE:` at the site and the case `AResponseFileThatCannotBeOpenedIsReportedAndDoesNotFailTheParse` recording it. The reasoning: refusing the command line instead would change this program's exit code for that input, and the specifying ticket's whole premise is that no exit code changes. If this should become an error, that is its own ticket.

## Second arm: the embedded in-process alias

**Measured by hand, both ways, 2026-11-30.** An embedded in-process alias (`isembedded="True"`) plus an instance in a redirected instance list, with `DATAPHOR_ALIAS_DIRECTORY` and `DATAPHOR_INSTANCE_DIRECTORY` pointing into a copy of the runtime layout:

| | `D4Runner.exe /AliasName:Embedded "select 1+1;"` |
|---|---|
| Before (the three stores absent from `D4Runner.deps.json`) | `Catalog store class "Alphora.Dataphor.DAE.Store.SQLite.SQLiteStore,Alphora.Dataphor.DAE.SQLite" could not be loaded. Check the catalog store class name setting (catalogstoreclassname) of this instance.` — exit **1**, nothing executed |
| After | `Executing D4 Script:` / `select 1+1;` / `2` / `Statement executed successfully` / `Status: Succeeded  Total Time: 00:00:00.0106764` — exit **0** |

To repeat it: build, copy `artifacts/layout/debug/bin` and `Libraries` to a scratch folder, write an `Aliases.config` holding an `InProcessAlias` with `IsEmbedded = true` and a `ServerConfigurations.config` holding `ServerConfiguration.DefaultInstance(<name>)` with `LibraryDirectories` pointed at the copy — the throwaway-program route `docs/contributing/running-the-samples.md` describes for creating an alias without the connect form — then run the command above with both environment variables set. Note that the embedded branch calls `InstanceManager.GetInstance`, which does **not** create a missing instance: without the instance list the run prints `Instance "D4RunnerEmbedded" not found.` and exits 1, which is not the defect.

**The "before" column was reproduced by stripping the three store libraries out of the copy's `D4Runner.deps.json`**, which is exactly the artifact difference the project references make. Worth knowing if you repeat it: the store assemblies appear under **two** key shapes in that file (`Alphora.Dataphor.DAE.SQLite/4.0.0-preview` *and* `Alphora.Dataphor.DAE.SQLite.Reference/4.0.0.0`), and a strip that removes only the first leaves the assembly in the host's trusted list and the run succeeds — which it did, on the first attempt, and briefly looked like the defect not existing.

**The derived invariant** in `HostProgramTest` replaces `_serverProgramDependencyFileNames`: every layout program whose dependency file names the server assembly must also name all three shipped catalog stores. `DAEConfigUtil.deps.json` is the one recorded exception — it compiles against `ServerConfiguration` and `InstanceManager` to edit the instance list and registers the Windows service rather than running a server — and the entry is asserted against the layout list and against its own dependency file, so it cannot go stale. **The guard was proved to bite**: with the three references removed and the solution rebuilt, the case fails with `D4Runner.deps.json names AlphoraDataphorServer.dll and so can start a server, but does not name Alphora.Dataphor.DAE.SQLite.dll, …; give the executable's project a reference to the store project, or record the program in _programsThatNameTheServerAndStartNone with the reason it starts none`.

## Tests added, and what each verifies

`tests/DAE.Server.Tests/D4RunnerCommandLineTest.cs`, 28 cases, no server and no engine, 116 ms:

| Case | What it pins |
|---|---|
| `TheDefaultsAreTheOnesTheProgramHasAlwaysUsed` | All twelve values a command line with only a script leaves at their defaults — including `User` = `Admin` and `PasswordEncrypted` = true, which are the published defaults rather than the obvious ones |
| `EverySwitchTakesItsValue` | Every switch, long form, parsed into the right field with the right type |
| `ASwitchIsIntroducedByEitherSlashOrDash` | `-Instance:` and `/Instance:` are the same switch |
| `TheShortNamesAreTheFirstLettersThatDidNotCollide` | The whole one-letter table, measured by probing all 52 letters, asserted both ways |
| `NamesAreMatchedCaseSensitively` | `/File:` works and `/file:` is an error; `/q+` is an error |
| `ANameOnItsOwnIsTrueForABooleanAndAnErrorForAnythingElse` | `/Quiet` is true; `/File` and `/Port` report `''` as an invalid value |
| `APlusMeansTrueAndAMinusMeansFalseForABooleanOnly` | `/Quiet+`, `/Quiet-`, `/PasswordEncrypted-`; and that `/Host+` is a host called `"+"` rather than an error |
| `AnEmptyValueIsNeverValid` | `/File:` and `/Quiet:` are errors |
| `TheNameEndsAtTheFirstColonPlusOrMinusAfterTheFirstCharacter` | `/Instance:-x` gives `-x`; `/Qu-iet` is unrecognized |
| `ThereIsNoPrefixMatching` | `/Pa:x` and `/Prom+` are unrecognized |
| `ASwitchPrefixWithNoNameIsUnrecognized` | `/` and `-` alone |
| `AnArgumentOfZeroLengthIsSkipped` | `""` on the command line is neither the script nor an error |
| `ASwitchGivenTwiceIsADuplicate` | `Duplicate '<name>' argument`, reported *before* the second value is looked at |
| `ASecondScriptIsADuplicate` | Two unnamed arguments give `Duplicate 'Script' argument` |
| `AScriptAndAFileTogetherAreBothAccepted` | Not an error; both values reach `Run`, which reads the file over the script |
| `ThePortIsAnInteger` | `/Port:8061`; `/Port:eight` is an error |
| `TheOptionsAreNamedCaseInsensitivelyAndMayBeCombined` | `None`, `showsuccessstatus`, `ShowPrepareTime, ShowExecutionTime`, and that `Loud` is an error |
| `AskingForTheUsageTextIsRefusedWithNothingReported` | `/?`, `-?`, `/help`, `/help+`, and that a bad switch beside `/?` is never reported |
| `ASpelledOutDenialIsNotAskingForTheUsageText` | `/help-` and `/help:x` are unrecognized switches, not usage requests; `/h` is not an abbreviation |
| `TheUsageTextNamesEverySwitchWithTheShortFormItHas` | Each switch and each short form appears once in the help text, searched with the wrapping collapsed — the check that keeps the captured constant and the parser's name table from drifting apart |
| `TheUsageTextIsWrappedAtEightyColumns` | No line past 80 columns, line feeds only, ends with one |
| `AResponseFileIsLexedIntoFurtherArguments` | Switches and a quoted script with spaces from a file |
| `AResponseFileMayNameAnotherOne` | Nesting works |
| `AResponseFileThatNamesItselfIsAnError` | **New behaviour**: the nesting limit, where the old parser overflowed the stack |
| `AnEmptyResponseFileSaysNothingAndIsNotAnError` | An empty file contributes no arguments |
| `AResponseFileThatCannotBeOpenedIsReportedAndDoesNotFailTheParse` | The kept oddity above |
| `AnUnbalancedQuoteInAResponseFileIsAnError` | `Error: Unbalanced '"' …` |
| `AResponseFileMayAskForTheUsageText` | `/?` inside a response file is still a usage request, as the old parser's separate pass made it |

`HostProgramTest` gained no case; its existing one was rewritten to derive its subjects. No test was added for the embedded-alias fix: the derived invariant is the regression guard, and a case would need a saved alias in a machine-wide list (known defect K18) — the specifying ticket called that out and the by-hand check above is the evidence.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors, **0 warnings from `D4Runner.csproj`** with `NoWarn 649` removed (that suppression existed only because the old parser assigned fields by reflection).
- `dotnet build Dataphor.slnx -c Release` — 0 errors; 204 warnings, the repository-wide set, none from this project.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~D4RunnerCommandLineTest|FullyQualifiedName~HostProgramTest|FullyQualifiedName~CliCommandLineTest|FullyQualifiedName~CliD4CommandTest|FullyQualifiedName~HostCommandLineTest"` — 51 passed, 15 s. The last three are the neighbouring command-line fixtures in the same assembly, included because the new project reference and the temporary qualification touched them.
- By hand, against the built layout: `D4Runner.exe /?` is **byte for byte** the pre-change capture (1,390 bytes, line feeds only, longest line 79, exit 1); `/Bogus` writes `Unrecognized command line argument '/Bogus'` to standard error and the help text to standard output, exit 1; `/File:` writes `'' is not a valid value for the 'File' command line option` the same way; `/Quiet+` with no script prints `Missing D4 script; include on command line or use /File: switch.` and the help text, exit 1; two unquoted script words print `Duplicate 'Script' argument`. Plus the embedded-alias run above.
- No full-suite run: per the project's stage rule that is CI's job. Nothing here touches the lexer, parser, compiler or build infrastructure.

## Known gaps, honestly

- **The help text has no byte-for-byte guard any more.** The generator that produced it is deleted, so the one-off comparison described above cannot be re-run. What remains is the structural check (every switch, every short form once, ≤80 columns, trailing line feed) plus a by-hand `D4Runner.exe /? ` capture. A reviewer who wants a stronger guard could check the text in as a golden file under `tests/goldens/`; I judged the structural check enough and did not, because a golden of a constant is close to a tautology.
- **The response-file lexer reproduces a quirk of the old one and is only partly covered.** A backslash before a double quote emits the quote **and** leaves it to be read again as a quoting delimiter, so `\"` both inserts a quote and toggles the quoted run. That is what the old lexer did (its multi-backslash counting loop was dead code — its condition was `index == args.Length && …`), and it is reproduced deliberately with a comment saying so, because a response file in the field may be written to it. No case covers `\"` itself; the covered paths are a quoted argument with spaces, an empty file, an unbalanced quote and nesting. **This is the most likely place for a defect in this change.**
- **`/Port` is parsed with `Int32.Parse(value)`, current culture, as the old parser did.** Not exercised under a non-invariant culture.
- **`/Prompt` reading a key from standard input is untouched and untested**, as is the whole of `Run` beyond the settings rename.
- **`Run` still null-checks `settings.User` and `settings.Password`**, which can no longer be null because the defaults are `"Admin"` and `""`. Left exactly as it was rather than tidied; a reviewer may prefer either.
- **The `[STAThread]` attribute on `Main` is kept**, with a comment saying why: harmless in a console program and removing it changes how the thread is initialized, which nobody asked for.

## Tripwires and accepted tradeoffs left in the code

- **`NOTE:` at the top of `D4RunnerCommandLine`** — why this program keeps a parser of its own instead of forwarding to `dataphor d4 run`: its console output is a frozen compatibility surface and the new tool's is not, so forwarding would make the first change to the new tool's output a silent break of this one. The specifying ticket asked for this note so the forward is not re-proposed. The duplication it accepts is the connection-alias construction shared with `src/hosts/Cli`.
- **`NOTE:` at `ReadResponseFile`'s catch block** — the reported-but-not-an-error behaviour described above.

## Documentation

- `docs/migration-notes.md`, *Platform and deployment*: one entry — switches, defaults, output and exit codes unchanged; the help text now wrapped at a fixed 80 columns rather than the console's width; a response file naming itself now an error instead of a hang; the shipped file list gains the three store assemblies, which the folder already holds, and an embedded in-process alias works through the program again.
- `docs/modernization-plan.md`: the K23 row (the file is gone, with the measured line counts and how the grammar is pinned), the WS10 `tool-d4runner-shim` row marked **Done** with both defects recorded, and the WS10 current-state sentence corrected to say both copies of the vendored parser are gone.
- `AGENTS.md`: one clause in the hosts row — the script runner's command line is its own since this ticket, and it references all three catalog stores for the reason `DAEServer.csproj` records.
