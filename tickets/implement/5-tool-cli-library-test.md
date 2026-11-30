description: Add commands to the new command-line program for listing the application packages a server knows about, installing one into a server, checking a package on disk for obvious faults before installing it, and running a package's own test scripts and reporting which passed.
prereq: tool-cli-skeleton
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/CommandLine.cs, src/hosts/Cli/LibraryCommands.cs (new), tests/DAE.Server.Tests/CliLibraryCommandTest.cs (new), docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md
difficulty: medium
----
# `dataphor library` — list, register, validate, test

The fourth WS10 work item.

A Dataphor **library** is the unit an application ships in: a directory `<Name>/` holding a descriptor `<Name>.d4l`, a `Documents/` folder of D4 scripts and form documents, optionally `Upgrades/`, and optionally a compiled assembly. Registering one with a server runs its registration script and loads its assemblies. Customer applications *are* libraries, so these four verbs are the ones a deployment reaches for most.

```
dataphor library list      [connection options] [--available] [--output text|json]
dataphor library register  [connection options] <Name>… [--no-reconciliation]
dataphor library validate  --library-directory <path>… [<Name>…]
dataphor library test      [connection options] <Name> [--document <name>…] [--timeout <seconds>] [--isolate] [--output text|json]
```

## `list`

Two questions an operator asks, and they have different answers:

- **registered** (the default) — what this server has loaded. The `LoadedLibraries` system view already answers it; `list` evaluates a D4 expression over it and prints name, version and default device.
- **available** (`--available`) — what is sitting in the library directories, registered or not. `LibraryUtility.GetAvailableLibraries(instanceDirectory, libraryDirectory, libraries)` answers that one and needs no server at all.

Print both states in one listing where a connection is available: each library, whether it is registered, and its version on disk and as loaded. That is the view that makes a stalled deployment obvious.

## `register`

Evaluate `RegisterLibrary(<Name>)`, or `RegisterLibrary(<Name>, false)` with `--no-reconciliation`, for each name in the order given. The engine registers a library's requisites for it.

**Then check that it actually happened, and report what did.** `register` must not report success on the strength of the call not throwing, for a reason already recorded on the board: `bug-attach-library-is-silent-when-it-finds-nothing` (blocked) found that `AttachLibrary` does nothing and raises nothing when the directory holds no descriptor for the name it was given, so a deployment finishes cleanly with the application not installed. `RegisterLibrary` is a different operator, but the lesson is the same shape and this verb is the place a deployment would be misled. So: read `LoadedLibraries` after each registration, report the version that is now loaded, and exit 1 with a message naming the library if it is not there. Record that reasoning at the site.

## `validate`

A check of a library **on disk**, before it is handed to a server. No connection, no engine — this verb takes `--library-directory` and not the connection options. What it checks, per library:

1. The directory holds `<Name>/<Name>.d4l`. The descriptor's file name is built from the library's name, never from the folder's, which is the trap behind the blocked ticket above: `AcmeApp-v2/AcmeApp-v2.d4l` is not a library called `AcmeApp`. Say which name a folder actually declares when the two differ.
2. The descriptor parses. `LibraryUtility.LoadFromFile(fileName, instanceDirectory)` reads it with the same deserializer the server uses, so a descriptor this verb accepts is one the server will accept.
3. Every file the descriptor lists exists in the library folder. This is the same check `tools/layout/Layout.csproj` makes at build time for the repository's own libraries — it turns the server's registration-time file-not-found error into a build error — and it is the single most useful thing to tell a deployment before it starts.
4. Every requisite library named in the descriptor is present in one of the `--library-directory` paths, and its version satisfies the requisite.
5. Every `.d4` document in `Documents/` parses with the D4 parser. Parsing is not compiling, so this catches a truncated or mis-edited script and nothing deeper; say exactly that in the help text so nobody reads a clean validate as a promise that registration will work.

Report every problem found rather than the first, with the library and the file named. Exit 0 only when every named library passed. With no names, validate every library found in the given directories.

## `test`

"Runs a library's D4 test scripts." In this product a D4 test script is an ordinary document that **runs**: it creates what it needs, exercises it, and a failure is an error raised out of a batch. There are no assertions and no result files — which is why the repository's own 136 coverage scripts are just documents in a library (`tests/libraries/TestFramework.Coverage.Scripts/Documents/`), run one at a time and judged by whether they raised.

So `test` means: for each selected document of the named library, run it as one D4 script and record whether it raised, with the error text and the elapsed time. Report a per-document table and a final count. Exit 0 only when every document passed.

**Which documents.** Every `*.d4` at the top level of the library's `Documents/` folder, extension compared exactly, in ordinal order of name — the same rule the repository's coverage runner uses, so that the tool and the harness mean the same thing by "the library's scripts". `--document <name>`, repeatable, narrows it. Nothing is inferred from a naming convention: point the verb at a library whose documents are tests. Say this in the help text, with the warning that running it against a shipped library would execute that library's registration scripts.

**Isolation.** By default one server (the connection the options describe) and one session and process per document, which is cheap and is what an operator wants for a quick run. `--isolate` gives each document a freshly started in-process engine in a directory of its own, which is what the repository's harness does because a script can leave the catalog in a state that breaks the next one. `--isolate` requires `--in-process`; combined with a remote connection it is a usage error.

**`--timeout`**, default 120 seconds per document, matching the coverage harness's default. A document that does not finish is a failure with a message saying the timeout expired, and the run goes on to the next one.

**What this verb deliberately is not.** It is not the repository's coverage harness. It carries no manifest, no known-failure list, no expected-error substrings and no pass/fail bookkeeping across runs: that machinery is this repository's own test infrastructure (`tests/DAE.Server.Tests/CoverageScripts.cs` and `coverage-manifest.json`), it is bound to NUnit, and it exists to hold *this* codebase to a recorded baseline. A shipped tool that reported a library's scripts against a baseline would need somewhere to keep the baseline, which is a product feature nobody has asked for. Record this at the site, because "reuse the L1 harness" is the first thing a reader will propose.

## Edge cases & interactions

- **`register` that silently does nothing.** Covered above, and the reason this verb reads the catalog back. *Test*: register a name no directory provides, and assert exit 1 with the name in the message.
- **`validate` where the folder name and the declared name differ.** The case from the blocked ticket. *Test* both directions: a folder whose descriptor declares another name, and a name whose descriptor is absent.
- **`validate` with a descriptor that is not well-formed, and one that is well-formed but is not a library.** The deserializer's error must reach the operator with the file named rather than as a stack trace. *Test* one.
- **`validate` with several `--library-directory` paths**, including one that does not exist and one that is a file. Several library directories is a supported configuration that nothing currently tests — `debt-multiple-library-directories-are-untested` is on the board for exactly that — so this verb must not assume one. *Test*: a requisite satisfied from the second directory of two.
- **`validate` with a circular requisite.** The engine has `IsCircularLibraryReference` for the registered case; on disk, a descriptor cycle must be reported rather than walked for ever. *Test*: two libraries requiring each other.
- **`list --available` must not create anything.** `LibraryUtility.GetAvailableLibraries` takes an instance directory, and library loading elsewhere in the product writes into the library directory (creates `General/`, may rewrite `.d4l` files). Reading an available list must leave both directories as they were. *Test*: list a directory copied under the run folder, and compare the file set before and after.
- **`test` where a document leaves the catalog changed.** The default shares one server across documents, so document *n* can break document *n*+1 and the report must not blame the wrong one. The report therefore says which mode it ran in, and the help text says `--isolate` is the answer. *By inspection*, plus one *test*: two documents where the first creates a table the second creates again, failing in the default mode and passing with `--isolate`. That is the one case that proves the two modes are actually different.
- **`test` of a document that never finishes.** The timeout path. The coverage harness learned that stopping a running script is delicate: aborting the process thread is the mechanism that works, and calling the engine's stop on the process races with the worker's own disposal (recorded in `test-harness-inprocess`'s completion notes, where it produced a null-reference failure). Do the same thing the harness settled on, and note at the site that this was measured there rather than here. *Test* with one document holding a long wait — keep its timeout to a couple of seconds so the case is cheap.
- **`test` of a library with no documents at all**, and with documents that are only comments. Both are runs of zero or more scripts that pass; not an error. *Test* the empty case.
- **`test` of a document whose name differs only by case**, and a `--document` name that matches nothing. The second is a usage error naming what was available. *Test* the second.
- **`test` against a remote server.** Allowed, and it runs the documents the **server** holds in its own library directory, not files on the caller's disk. That distinction will catch someone out; say it in the help text. *By inspection*.
- **Interaction with `debt-library-administration-coverage` and `debt-library-upgrades-coverage`** (both complete): the library operators these verbs call are already covered at the engine layer, so no case here re-tests `RegisterLibrary` itself. What is new is the on-disk validation and the document runner.

## Tests

One fixture, `tests/DAE.Server.Tests/CliLibraryCommandTest.cs`. The `validate` cases need no server and build their libraries as small descriptor files under a temporary directory, which makes them fast and makes the odd shapes above easy to construct. The `register`, `list` and `test` cases use an in-process engine in a directory of its own with a copied library folder, as the rest of the suite does.

Run, and name in the handoff: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliLibraryCommand|FullyQualifiedName~LibraryAttach|FullyQualifiedName~LibraryLoading|FullyQualifiedName~LibraryUpgrade"`.

## TODO

- `LibraryCommands.cs`: the four verbs.
- `list`: registered from `LoadedLibraries`, available from `LibraryUtility.GetAvailableLibraries`, both in one listing, both output formats.
- `register`: the ordered calls, then the read-back, with the reasoning note at the site.
- `validate`: the five checks, every problem collected, no connection options.
- `test`: document discovery, the two isolation modes, the timeout using the mechanism the coverage harness settled on, the per-document report, and the note saying why this is not the coverage harness.
- Register the `library` group in `CommandLine.cs`.
- Write `CliLibraryCommandTest` with the cases marked *Test* above.
- Extend `docs/users-guide/command-line-tools.md`: the four verbs, what `validate` does and does not prove, which documents `test` runs and the warning about pointing it at a shipped library, and that a remote `test` runs the server's documents rather than the caller's files.
- Extend `docs/architecture/command-line-tools.md` with the sentence that the tool's document runner and the repository's coverage harness are deliberately separate, and why; check the page with `python tools/docs-size-check/check_size.py`.
- Mark the `tool-cli-library-test` row of the WS10 table in `docs/modernization-plan.md` **Done**.
