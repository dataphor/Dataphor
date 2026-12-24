description: One automated test gives every script in a library two seconds to finish, and fails on a slow build machine because the script that should pass needed slightly longer than that. Make the test reliable without weakening what it proves.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/CliLibraryCommandTest.cs, src/hosts/Cli
repro: verified
severity: edge-case
likelihood: unusual
----
**Gardener, 2026-12-24:** in the 4.0 release cut, because a red build run hides a real failure.

The *Build and test* workflow failed on `ticket(review): bug-calling-an-aggregate-operator-after-a-rights-change-ends-the-server`, in Debug only; Release passed on the same commit. The only failure was `CliLibraryCommandTest.ADocumentThatDoesNotFinishIsAFailureAndTheRunGoesOn`. The commits since the last green Debug run (`ticket(implement): bug-a-nested-transaction-is-not-reflected-at-the-database`) do not obviously touch this command.

The case runs `dataphor library test Probe.Slow --timeout 2`. `Forever` was stopped after 2,003.6 ms, as it should be. `ZSucceeds`, which should then pass, was reported `timedOut` after 2,381.3 ms.

Two explanations, to be told apart before changing anything:

- **The machine was slow.** Build machines ran up to ten times slower than usual the same day, and the one limit applies to both documents. Then the case needs a limit with room for `ZSucceeds`, or another arrangement that does not depend on the machine's speed.
- **The stopped document was still running** and competed with the next one, or delayed its start. Then the command counts one document's time against another, which is a defect in the command and not in the test.

The case must go on proving both halves: a document that does not finish is stopped and reported as a failure, and the documents after it still run and pass. Do not skip it or drop either assertion.
