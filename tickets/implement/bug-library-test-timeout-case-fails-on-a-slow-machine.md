description: One automated test gives every script in a library two seconds to finish, and fails on a slow build machine because the script that should pass needed slightly longer than that. Make the test reliable without weakening what it proves.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/CliLibraryCommandTest.cs, src/hosts/Cli/LibraryCommands.cs
difficulty: easy
repro: verified
severity: edge-case
likelihood: unusual
----
`CliLibraryCommandTest.ADocumentThatDoesNotFinishIsAFailureAndTheRunGoesOn` runs `dataphor library test Probe.Slow --timeout 2` over two documents: `Forever`, which loops, and `ZSucceeds`, which creates a table. It failed once in CI (run 51680598787, Debug, 2026-12-24) because `ZSucceeds` did not finish in 2 s.

## Cause: the machine was slow

The other explanation, that the stopped document was still running or that its time was charged to the next one, is ruled out:

- `Run` in `src/hosts/Cli/LibraryCommands.cs` runs documents one after another and starts a new stopwatch for each. After stopping a document it waits up to 10 s (`AbortWait`) for that document's thread to end, and only then records the elapsed time. CI recorded 2,003.6 ms for `Forever`, so its thread had ended 3.6 ms after the limit, before `ZSucceeds` started.
- The CI case took 7.9 s in all, of which the two documents account for 4.4 s. The other 3.5 s went on starting and stopping the engine, which takes about 0.25 s in the neighbouring cases of the same run.
- Measured locally, Debug, 8 runs of each arrangement on an idle machine: `ZSucceeds` took 43 to 118 ms after `Forever` and 104 to 222 ms alone. With the program sharing one core with six busy processes it took 804 and 835 ms after `Forever` (2 runs) and 1,008 ms alone (1 run). It slows down with the machine, and running after `Forever` does not make it slower.

## The test change

Keep the 2 s limit as the ordinary case, and repeat the run with a 30 s limit only when the 2 s run reports `ZSucceeds` as `timedOut`. All the assertions are made on the last run, so both halves are still proved: `Forever` failed, timed out and says so with that run's limit, and `ZSucceeds` succeeded.

- The repeat cannot hide the defect the ticket worried about. `Forever` uses up whatever limit it is given, so a command that charged its time to the next document would fail at 30 s as well.
- A single larger limit was rejected because `Forever` always spends all of it: every run would pay for the slow machine.
- A document that timed out may or may not have created its table, and the fixture's catalog is shared, so each attempt needs a library and a table name of its own (for example `Probe.Slow` and `Probe.SlowAgain`).
- Say in the test's comment why the repeat exists, and write to the test output when it happens.

## A small wrong message in the same command

`Run` ignores whether the second wait, `thread.Join(AbortWait)`, succeeded, and always reports "The document did not finish within N s and was stopped." Reproduced: a document holding `Sleep(45000);` run with `--timeout 2` is reported as stopped after 27 s (15 s for the engine to give up with `ProcessNotResponding`, then the 10 s wait) while it is still running, and the next document runs beside it. Standard error does carry the engine's "did not respond to the terminate request" text; the report, and the JSON, do not.

Use the result of that wait: keep the present text when the thread ended, and otherwise say that the document did not finish within N s and could not be stopped, so it may still be running. Going on to the next document stays as it is. Do not add an automated test for this: the only reproduction costs at least 27 s a run. Check it by hand with the `Sleep` document and record the output in the handoff.

## TODO

- Change the test as above, and check that it still passes at the first attempt in about 2 s on an idle machine.
- Check the repeat path once by temporarily making `ZSucceeds` slower than 2 s (`Sleep(3000);` before the `create table`), then take that out.
- Correct the message in `Run`, and check it by hand.
- Preserve both files' tabs, line endings and byte-order-mark state.
- Build `Dataphor.slnx`, then run `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliLibraryCommandTest"`.
