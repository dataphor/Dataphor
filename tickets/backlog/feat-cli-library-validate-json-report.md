description: The command that checks an application's library folders before they are shipped reports what it found only as prose for a person to read, so a build that wants to act on the findings has to parse English — every other reporting command in the tool can also answer in a machine-readable format.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/LibraryCommands.cs, docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools/command-groups/library-group.md, tests/DAE.Server.Tests/CliLibraryCommandTest.cs
difficulty: easy
tradeoffs: The exit code already says whether every library passed, which is all a build gate needs, so the only thing this adds is a report a build can read field by field instead of printing to a log — and nobody has asked for it yet.
----
## What is missing

`dataphor library validate` checks library folders on disk — the descriptor, the files it lists, the libraries it requires, the names and the syntax of its documents — and reports every problem it found. It writes one format: lines of prose for a person to read, with the exit code saying whether anything was wrong.

Every other command in the tool that reports a result takes `--output json` as well as `--output text`: `library list`, `library test`, `catalog verify`, `server list`, and both `d4` verbs. `validate` takes no `--output` at all, so giving one is answered with the parser's *unrecognized argument* rather than with a reason.

That matters for the caller this verb was built for. The user's guide tells a build to run `validate` against the folder it is about to ship; a build that wants to annotate its own output — this library, this file, this problem — has to scrape the text, and the text is not a contract anybody has promised to keep stable.

## What it would be

`--output json` on `validate`, from the same two format names the rest of the program uses, writing one JSON document on standard output and nothing else there. The shape the group's other verbs already set the pattern for: a top-level object saying whether every library passed and how many were checked, and an array of libraries, each with its name, the directory it was found in, and its problems. A problem's text can stay the prose the text format prints; what a caller needs is which library and how many, not a taxonomy of problem kinds — though a short kind per problem (`descriptor`, `file`, `requisite`, `cycle`, `document-name`, `document-syntax`) would let a build treat a missing file differently from an unparseable document, and the checks are already written one method per kind.

Two things it should keep as they are: the problems that belong to a library directory rather than to a library (a directory that is not there, a directory that is a file, two directories holding the same library) go to standard error today and should stay separable from the per-library findings; and the exit code keeps its current meaning, so a build that only gates on pass or fail needs no change.

## Use case

A build machine runs `validate` over the folder it has just assembled and fails the build with a message naming each library and each problem, without either parsing prose or printing the whole report into a log for a human to read later.
