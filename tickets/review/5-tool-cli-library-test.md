description: Review the new command-line commands for listing, installing, checking and running the application packages a Dataphor server knows about.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/LibraryCommands.cs (new), src/hosts/Cli/CommandLine.cs, src/hosts/Cli/ConnectionOptions.cs, src/hosts/Cli/D4Commands.cs, src/hosts/Cli/Dataphor.Cli.csproj, tests/DAE.Server.Tests/CliLibraryCommandTest.cs (new), docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md, docs/architecture/command-line-tools/command-groups.md, docs/architecture/command-line-tools/command-groups/{server,catalog,library}-group.md (new), docs/migration-notes.md, docs/modernization-plan.md
difficulty: medium
----
# Review: `dataphor library list / register / validate / test`

The fourth WS10 command group landed as `src/hosts/Cli/LibraryCommands.cs` (1,900 lines, four verbs), registered in `CommandLine.cs`, with `CliLibraryCommandTest` (14 cases, about 15 s) beside it. The build is 0 warnings, 0 errors; the whole solution builds.

## What each verb does, and how to see it

Build first (`dotnet build Dataphor.slnx`); the program is `artifacts/layout/<config>/bin/dataphor.exe`, or `artifacts/bin/Dataphor.Cli/debug/dataphor.exe`.

**`list`** reads three system tables - `Libraries` (available), `LoadedLibraries` (registered) and `LibraryVersions` (the version each registered library was registered at) - and merges them into one listing, in text or `--output json`. Three merged rows and not a join, because the sets do not nest: a library can be registered with its folder gone, and *registered, no version on disk* is one of the two states an operator is looking for. The other is *available and not registered*, which is what a deployment that stopped half way leaves behind; the summary line counts both, and a third count for a library whose two versions differ (an upgrade that has not been run).

```
> dataphor.exe library list --in-process --instance Scratch --library-directory <a copy> --instance-directory <a temp folder>
Library       Registered  On disk  Registered at  Default device
Frontend      no          3.0.0.0
General       yes         *        *
SimpleDevice  no          3.0.0.0
System        yes         4.0.0.0  4.0.0.0        System.Temp
4 libraries: 2 registered, 2 available and not registered.
```

`--available` is the one command in the program that reads library directories with **no server and no engine**, so it takes `--library-directory` with no `--in-process` (a small, documented addition to `ConnectionOptions.AddTo`). It refuses `--alias`, `--host`, `--port` and `--instance-directory` rather than ignoring them. Try it against the runtime layout: `dataphor.exe library validate --library-directory artifacts/layout/debug/Libraries` and `... library list --available --library-directory artifacts/layout/debug/Libraries` are both safe to run against the layout itself, because neither writes anything.

**`register`** evaluates `RegisterLibrary(<name>)` - or `RegisterLibrary(<name>, false)` with `--no-reconciliation` - for each name in order, **then reads the catalog back** and reports the version now registered. That read-back is the verb's reason for existing (the ticket's, and recorded in the method's remarks): the lesson of `bug-attach-library-is-silent-when-it-finds-nothing`, which is in `tickets/fix/` now. A library still not registered afterwards is exit 1 naming it, even with nothing raised.

**`validate`** is the new mechanism: a check of library folders on disk, with no server, so it takes `--library-directory` (repeatable, required) instead of the connection options. Five checks, every problem collected rather than the first: the descriptor is there under the **folder's** own name, it parses with the server's own deserializer, every file it lists is there, every requisite is present at a version `VersionNumber.Compatible` accepts, and every `.d4` document parses. Two useful things to run it against:

- `library validate --library-directory libraries` (the repository's source tree) reports the assemblies that only the build's runtime layout carries - which is the same check `tools/layout/Layout.csproj` makes, seen from the other side.
- `library validate --library-directory artifacts/layout/debug/Libraries` reports 35 libraries, 31 clean, and **exactly the nine documents `ParserRoundTripCorpusTest` already records in its `AllowList` as unparseable 3.x syntax** (`Domains.d4`, `EntryLibrary.d4`, `IStringLibrary.d4`, `LibraryDomains.d4`, `PresentationLibrary.d4`, `Serialization.d4`, `SerializationDomains.d4`, `ForeignSuperKeysAndConstantReferences.d4`, `UnsupportedOracleOperators.d4`, plus `Sample.Common/D4LanguageTour.d4`). That agreement with an existing reviewed inventory is the best evidence the document check is right.

**`test`** runs a library's `.d4` documents one at a time through the Frontend library's `ExecuteScript` operator - the same call the repository's coverage harness makes for its 136 scripts - and reports which raised, in text or JSON, exiting 0 only when every document passed. Two modes: one shared server with a process per document (the default), or `--isolate`, which needs `--in-process` and gives each document a freshly started engine in a temporary instance directory it deletes afterwards. `--timeout` is 120 s per document by default.

To see the two modes differ, build a library with two documents that both `create table ProbeOne { ID : Integer, key { ID } };`, put it in a library directory with `Frontend` and `SimpleDevice`, register Frontend, then run `library test <lib>` (second document fails) and `library test <lib> --isolate` (both pass). That is what `ADocumentThatBreaksTheNextOneFailsAgainstOneServerAndPassesWithIsolate` does.

## Decisions a reviewer should weigh

These are the places where the implementation chose, rather than followed, and each is argued at its site:

- **`test` needs the Frontend library registered**, because a library's documents are reachable only through that library's document system (`Frontend.Documents`, `Frontend.ExecuteScript`). Not in the ticket; it is reported as a clear failure naming the library to register. The alternative - reading the files from disk - cannot serve a remote server, which the ticket requires.
- **The timeout stops a document the way the product's own stop button does** (`Dataphoria/TextEditor/ScriptExecutor.AsyncStop`): `StopProcess(<id>)` on a second process of the same session. The ticket asked for "the same thing the harness settled on", which is `Engine.TerminateProcessThread` - an engine-object call no remote client can make. The D4 operator reaches that same thread abort through `Engine.TerminateProcess`, which then also disposes the process; the worker thread therefore swallows what its own `StopProcess` raises, and `ServerProcess.Dispose` has taken the process latch since the defect the ticket cites was fixed. Measured by hand and by test: the timed-out document is reported as a timeout, the next document runs, and nothing stray reaches either stream.
- **`--isolate` registers Frontend *and the library under test*** in each fresh engine, and puts the session's current library back afterwards (registering a library leaves it set to that library - the reproducibility problem `CatalogCommands.RestoreTheCurrentLibrary` records), so that a document creates its objects in `General` in both modes. The ticket did not say what a fresh engine should carry.
- **A document is one `ExecuteScript` call**, so the whole document is one statement to the engine - the harness's own default. What that means for transactions is not measured and deliberately not claimed in the documentation.
- **`list --available` refuses `--instance-directory`** (it configures an engine, and none is started). Mine, not the ticket's.
- **A `--document` that matches nothing is exit 2**, decided after the connection is open, on the precedent the user's guide already records for two `catalog rebuild --fresh` refusals.

## Known gaps

- **Nothing was run over a socket.** Every case and every hand-run is `--in-process`. So the one thing a remote `test` adds - that it runs the **server's** documents and not files on the caller's disk - is argued from where the document list comes from (a server-side table) and documented, not measured. The catalog group's review did run its verbs against `dataphor server run` on a private instance list; the same is worth doing here for `list`, `register` and `test`.
- **`Frontend.Documents` lists only a document whose file name is a valid D4 identifier** (`FrontendLibrary.FromFileName` → `Parser.IsValidIdentifier`). So a file like `my-script.d4` is not run by `test` and is not reported as skipped either, where the ticket's rule says "every `*.d4` at the top level". The verb cannot see the files at all against a remote server, so it cannot report the difference; `validate` can, and reporting such a document there is the natural home for it. Not done.
- **Not covered by a test:** `--no-reconciliation` (it only changes the operator's second argument, and the fixture has no device to reconcile); the suspect-library line in `list` (it needs a library that fails to load); the text format of `list` and of the `test` report (hand-verified, JSON asserted); registering a library that is already registered (hand-verified: "was already registered at version X; nothing was done").
- **`LibraryCommands.cs` is 1,900 lines**, the largest file in the project. A `NOTE:` at the class says to split by verb if a fifth verb arrives, rather than growing it.
- **Two tripwires are recorded as `NOTE:`s**: the file-size one above, and the cost of `--isolate` (an engine start and a Frontend registration per document; the step to take if it ever matters is the harness's template-instance copy rather than a fresh registration).

## Tests added

One fixture, `tests/DAE.Server.Tests/CliLibraryCommandTest.cs`. The `validate` cases build their libraries with the product's own serializer (`LibraryUtility.SaveToFile`) under a directory of their own and reach no server; the `list`, `register` and `test` cases share one run folder with an in-process engine, because registering Frontend is a second or two and every `test` case needs that library's document system - each case names a library of its own, so nothing one case leaves in the catalog is anything another asks about.

| Case | What it verifies |
|---|---|
| `EveryRefusedCommandLineExitsWithTheUsageCodeAndSaysWhy` | 13 refused command lines: no verb, an unknown verb, each verb's missing positional, `validate` with no `--library-directory`, a positional that is a misspelled switch, `--available` beside `--host` and beside `--instance-directory`, a directory switch with no `--in-process`, `--isolate` with no `--in-process`, `--timeout 0`, and an unknown `--output` on two verbs - each exit 2 with the reason on one of the two streams |
| `ValidateReportsEveryProblemOfOneLibraryAndNotJustTheFirst` | Three checks at once on one library (a declared name that differs from the folder's, a listed file that is not there, a document that does not parse) all reported together - which is the collect-every-problem promise |
| `ValidateOfANameWhoseDescriptorIsAbsentSaysWhatTheFolderHolds` | The `AcmeApp` / `AcmeApp-v2` trap from the other side: a folder that is there and holds a descriptor under another name is reported with both names |
| `ValidateReportsADescriptorItCannotRead` | A descriptor that is not well-formed XML and one that is well formed and is not a library: the reader's own message with the file named, and no stack trace |
| `ValidateFindsARequisiteInTheSecondOfSeveralLibraryDirectories` | Several `--library-directory` paths: a requisite satisfied from the second, with a path that is not there and a path that is a file both reported and neither stopping the check (`debt-multiple-library-directories-are-untested` is about that configuration) |
| `ValidateReportsACircularRequisiteRatherThanWalkingIt` | Two libraries requiring each other, reported as the path that closes the cycle |
| `ListingWhatIsAvailableAsksNoServerAndCreatesNothing` | The whole run folder, directories included, and this run's instance list are byte-for-byte as they were afterwards; and `registered` is JSON null rather than false, because no server was asked |
| `ListingAnInstanceSaysWhichLibrariesAreRegisteredAndAtWhichVersion` | The merged listing: a registered library with both versions equal, and an available one with `registered` false and no registered version |
| `RegisteringALibraryReportsTheVersionItIsNowRegisteredAt` | The read-back: the version in the report comes from the catalog after the registration, not from the command line |
| `RegisteringALibraryNoDirectoryProvidesFailsWithItsNameInTheMessage` | Exit 1 with the library named |
| `ADocumentThatBreaksTheNextOneFailsAgainstOneServerAndPassesWithIsolate` | The one case that says the two isolation modes are different, and that the report says which mode it ran in |
| `ADocumentThatDoesNotFinishIsAFailureAndTheRunGoesOn` | A document stopped after a 2 s timeout is reported as a timeout, and the document after it still runs |
| `ALibraryWithNoDocumentsIsARunOfNothingAndASuccess` | Zero documents is exit 0 |
| `ADocumentNameThatMatchesNothingIsAUsageErrorNamingWhatWasAvailable` | Exit 2 naming the documents the library has |

## What was run

- `dotnet build Dataphor.slnx` - 0 warnings, 0 errors.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliLibraryCommand"` - 14 passed, 14 s.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliCommandLineTest|FullyQualifiedName~CliD4CommandTest|FullyQualifiedName~CliCatalogCommandTest|FullyQualifiedName~CliServerCommandTest|FullyQualifiedName~CliOutputEncodingTest"` - 36 passed, 54 s (the fixtures that cover the three files this change touched besides the new one; `CliCommandLineTest` is the one that pins `--library-directory` still being refused without `--in-process` everywhere else).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LibraryAttach|FullyQualifiedName~LibraryLoading|FullyQualifiedName~LibraryUpgrade|FullyQualifiedName~LibraryDrop"` - 20 passed, 50 s (the engine-layer library coverage the ticket named).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~HostProgramTest"` - 4 passed (the program-list and dependency-file checks; no reference was added).
- `python tools/docs-size-check/check_size.py` - 22 files, 0 over the limit. `python tools/docs-link-check/check_links.py` - 0 errors.
- By hand against the built program: `--help` at both levels; `validate` over `libraries/`, over the runtime layout, and over a tree of eight deliberately wrong libraries (declared-name mismatch, absent descriptor, malformed and not-a-library descriptors, a cycle, a version mismatch, a duplicate library in two directories, a directory that is a file); `list --available` in both formats; and `list`, `register` (new, already-registered, not-found) and `test` (both modes, both formats, a timeout, an empty library, a document that matches nothing, a name that differs only by case) over an in-process engine on a copy of three library folders under a scratch directory.

## Suggested review passes

- One ring wider on the tests: the four commands above, plus `CoverageScripts` is **not** needed (no engine code changed).
- The three documentation changes: the user's guide's new [Libraries](../../docs/users-guide/command-line-tools.md#libraries) section, the architecture page split (`command-groups.md` went past the 1,500-word cap with this group added, so it is now a parent page beside `command-groups/server-group.md`, `catalog-group.md` and `library-group.md`, with the text moved verbatim and the parent rewritten as an index - new files and an edit in one commit, which the repository's "moving a file and editing it are separate commits" rule would otherwise split), and the plan's WS10 row, whose command table also had its claim that `test` uses the L1 harness corrected.
- The shared-surface changes: `ConnectionOptions.AddTo(Command, Func<CommandResult,bool>)` and `ConnectionOptions.ConnectInProcessTo`, and `D4Commands.IsSwitchShaped` becoming `internal` so that the library and document positionals are held to the same rule.
