description: One automated test gave every script in a library two seconds to finish and failed on a slow build machine; it now tries again with a longer limit when that happens. The command it tests also no longer claims to have stopped a script that is still running.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/CliLibraryCommandTest.cs, src/hosts/Cli/LibraryCommands.cs, docs/users-guide/command-line-tools.md
difficulty: easy
repro: verified
severity: edge-case
likelihood: unusual
----
`CliLibraryCommandTest.ADocumentThatDoesNotFinishIsAFailureAndTheRunGoesOn` runs `dataphor library test --timeout 2` over `Forever`, which loops, and `ZSucceeds`, which creates a table. It failed once in CI because the machine was too slow to run `ZSucceeds` in 2 s; the fix stage ruled out the stopped document affecting the next one.

## What changed

- **The test.** It still runs with a 2 s limit. Only when that run reports `ZSucceeds` as `timedOut` does it run once more, with a 30 s limit, over a second library (`Probe.SlowAgain`) whose table has a name of its own. The repeat writes the first run's output to the test output. The document assertions are made on the last run; the exit code is asserted on every run. The two libraries are written by the new helper `WriteSlowLibrary`. No test was added.
- **The message.** `Run` in `LibraryCommands.cs` now uses the result of `thread.Join(AbortWait)`. A document whose thread did not end is reported as "did not finish within N s and could not be stopped, so it may still be running." The text for a stopped document is unchanged, and the run still goes on to the next document.
- **The user's guide**, `command-line-tools.md`: the `--timeout` paragraph describes the second message, and `timedOut` is described as "ran out of time" rather than "was stopped".

No migration note: the `dataphor` tool is new in 4.0, so no existing application or script reads this message.

## What was checked

- `dotnet build Dataphor.slnx`: 0 errors.
- `--filter "FullyQualifiedName~CliLibraryCommandTest"`: 16 of 16 passed, exit code 0. The changed case took 3 s and did not repeat.
- The repeat path, with `Sleep(3000);` temporarily before the `create table`: both documents timed out at 2 s, the repeat ran, and the case passed in 41 s. The `Sleep` was then removed and the 16 cases above were run on the final code.
- The new message, by hand, with a library holding `ASleeps` (`Sleep(45000);`) and `ZSucceeds`, run in-process with `--timeout 2`. The JSON output carries the same message, with `timedOut` true. The text output:

```
Stopping "ASleeps" after its timeout: Runtime error: Process did not respond to the terminate request within the termination timeout. (…)
  FAIL  ASleeps (27042 ms)
          The document did not finish within 2 s and could not be stopped, so it may still be running.
  PASS  ZSucceeds (70 ms)
2 documents: 1 passed, 1 failed.
```

- `tools/docs-link-check/check_links.py`, with the options `docs.yml` gives it, passes.
- Both C# files keep their byte-order mark, tabs and CRLF line endings.

## Known gaps

- The new message has no automated test, as the ticket decided: the only reproduction costs at least 27 s a run.
- A machine that needs more than 30 s for `ZSucceeds` still fails the case. The slowest measured time was about 1 s, on one core shared with six busy processes.

## Review findings

Reviewed the diff of `ticket(implement): bug-library-test-timeout-case-fails-on-a-slow-machine` and the code around it: `Run`, `Worker` and `StopTheDocument` in `LibraryCommands.cs`, and the changed test and its helpers.

- **Correctness of the message: no defect.** `Join` returns false exactly when the document's thread is still alive, including when the time ran out before the document's process had started and there was nothing to stop. The later documents still run, and the exit code is unchanged.
- **The test: no defect.** The repeat happens only when `ZSucceeds` is reported as timed out; any other failure of either document fails on the first run. A command that charged one document's time to the next would fail the repeat too, because `Forever` uses the whole limit. The repeat has its own library and table, so it cannot collide with what the first run left. No test was cut or added: a test of the new message would cost at least 27 s a run, for one choice between two strings.
- **Documentation: one minor finding, fixed.** The guide said the documents after one that could not be stopped "ran beside it". That is not certain (it may have ended meanwhile, and `--isolate` gives each document an engine of its own), so it now says they "may have run beside it". No other page describes this message, and no migration note is owed because the tool is new in 4.0.
- **Major findings, tickets filed, tripwires: none.** The one remaining limit, a machine needing more than 30 s for `ZSucceeds`, is under *Known gaps* and is far from anything measured.
- **Source hygiene:** byte-order marks and CRLF line endings are intact in both C# files.

What was run:

- `dotnet build Dataphor.slnx`: 0 errors.
- Every `Cli*` fixture of `tests/DAE.Server.Tests`, because they all drive the program the change is in: 51 of 51 passed for `CliLibraryCommandTest`, `CliCatalogCommandTest`, `CliD4CommandTest`, `CliServerCommandTest` and `CliOutputEncodingTest`, and 12 of 12 for `CliCommandLineTest`, `CliReplTest` and `CliSetAdminPasswordTest`, both with exit code 0. No coverage scripts: the engine is not touched.
- `check_links.py` with the workflow's options, and `check_paths.py`: no errors.
